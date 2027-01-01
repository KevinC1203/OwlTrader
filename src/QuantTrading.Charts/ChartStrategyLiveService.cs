namespace QuantTrading.Charts;

using System.Collections.Concurrent;
using QuantTrading.Abstractions;
using QuantTrading.Application;
using QuantTrading.Backtest.BarHistorical;
using QuantTrading.DataCatalog;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy;
using QuantTrading.Strategy.Execution;
using QuantTrading.Strategy.Live;
using QuantTrading.Charts.Settings;
using QuantTrading.TradingCalendar;

public sealed class ChartStrategyLiveService : IDisposable
{
    private readonly ITradingApplicationService _trading;
    private readonly StrategyCatalog _catalog;
    private readonly ParquetDataCatalog _dataCatalog;
    private readonly ChartStrategyService _strategies;
    private readonly SymbolSettingsStore? _symbolSettings;

    private readonly SymbolMappingStore? _symbolMappings;
    private readonly TaifexContractRollover _rollover;
    private readonly TaifexHolidayCalendar _holidays;
    private readonly Dictionary<string, string> _logicalByPhysicalQuote = new(StringComparer.OrdinalIgnoreCase);
    private readonly VirtualPositionManager _virtualPositions = new() { Mode = StrategyExecutionMode.AA };
    private readonly ConcurrentDictionary<string, ChartLiveStrategyRunner> _runners = new();
    private readonly ConcurrentDictionary<string, string> _runningFingerprints = new(StringComparer.Ordinal);
    private IDisposable? _marketListener;
    private PeriodicTimer? _sessionFlushTimer;
    private Task? _sessionFlushTask;

    public ChartStrategyLiveService(
        ITradingApplicationService trading,
        StrategyCatalog catalog,
        ParquetDataCatalog dataCatalog,
        ChartStrategyService strategies,
        string instrumentsConfigPath,
        string holidayConfigPath,
        SymbolSettingsStore? symbolSettings = null,
        SymbolMappingStore? symbolMappings = null)
    {
        _trading = trading;
        _catalog = catalog;
        _dataCatalog = dataCatalog;
        _strategies = strategies;
        _symbolSettings = symbolSettings;
        _symbolMappings = symbolMappings;
        _holidays = Directory.Exists(holidayConfigPath)
            ? TaifexHolidayCalendar.LoadFromDirectory(holidayConfigPath)
            : TaifexHolidayCalendar.LoadFromFile(holidayConfigPath);
        _rollover = TaifexContractRollover.Load(instrumentsConfigPath, _holidays);
    }

    public IReadOnlyDictionary<string, ChartLiveStrategyStatus> GetAllStatuses()
    {
        var result = new Dictionary<string, ChartLiveStrategyStatus>(StringComparer.Ordinal);
        foreach (var pair in _runners)
        {
            result[pair.Key] = pair.Value.GetStatus();
        }

        return result;
    }

    public ChartLiveStrategyStatus? GetStatus(string entryId) =>
        _runners.TryGetValue(entryId, out var runner) ? runner.GetStatus() : null;

    public Task ValidateLiveEnableAsync(ChartStrategyEntry entry, CancellationToken cancellationToken)
    {
        if (!entry.LiveTradingEnabled)
        {
            return Task.CompletedTask;
        }

        if (string.IsNullOrWhiteSpace(entry.AccountId))
        {
            throw new InvalidOperationException("AccountId is required for live trading.");
        }

        if (!_trading.IsMultiBrokerLiveRuntimeActive)
        {
            throw new InvalidOperationException(
                "Multi-broker live runtime is not started. Start the live runtime before enabling strategy live trading.");
        }

        return Task.CompletedTask;
    }

    public async Task<ChartStrategyListDocument> ApplyPutAsync(
        ChartStrategyListDocument previous,
        ChartStrategyListDocument incoming,
        CancellationToken cancellationToken)
    {
        if (ChartStrategyLiveExecutionFingerprint.OnlySelectionChanged(previous, incoming))
        {
            return _strategies.SaveDocument(incoming);
        }

        foreach (var entry in incoming.Entries)
        {
            var prev = previous.Entries.FirstOrDefault(e => string.Equals(e.Id, entry.Id, StringComparison.Ordinal));
            var wasLive = prev?.LiveTradingEnabled == true;
            if (entry.LiveTradingEnabled && (!wasLive || RequiresRestart(prev, entry)))
            {
                await ValidateLiveEnableAsync(entry, cancellationToken).ConfigureAwait(false);
            }
        }

        var saved = _strategies.SaveDocument(incoming);
        try
        {
            await SyncRunnersAfterSaveAsync(previous, saved, cancellationToken).ConfigureAwait(false);
            return saved;
        }
        catch
        {
            await RollbackFailedLiveEnableAsync(saved, previous).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<ChartStrategyListDocument> TryEnableLiveBeforeSaveAsync(
        ChartStrategyListDocument previous,
        ChartStrategyListDocument incoming,
        CancellationToken cancellationToken)
    {
        if (ChartStrategyLiveExecutionFingerprint.OnlySelectionChanged(previous, incoming))
        {
            return incoming;
        }

        foreach (var entry in incoming.Entries)
        {
            var prev = previous.Entries.FirstOrDefault(e => string.Equals(e.Id, entry.Id, StringComparison.Ordinal));
            var enabling = entry.LiveTradingEnabled && prev?.LiveTradingEnabled != true;
            var criticalRestart = entry.LiveTradingEnabled && prev?.LiveTradingEnabled == true && RequiresRestart(prev, entry);
            if (!enabling && !criticalRestart)
            {
                continue;
            }

            try
            {
                await ValidateLiveEnableAsync(entry, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                entry.LiveTradingEnabled = prev?.LiveTradingEnabled ?? false;
                throw new InvalidOperationException(ex.Message, ex);
            }
        }

        return incoming;
    }

    public async Task<ChartLiveStrategyStatus> StartAsync(string entryId, CancellationToken cancellationToken)
    {
        await StopAsync(entryId).ConfigureAwait(false);
        var entry = LoadEntry(entryId);
        if (!entry.LiveTradingEnabled)
        {
            throw new InvalidOperationException("Live trading is not enabled for this strategy entry.");
        }

        await ValidateLiveEnableAsync(entry, cancellationToken).ConfigureAwait(false);
        var runner = await CreateAndStartRunnerAsync(entry, cancellationToken).ConfigureAwait(false);
        _runners[entryId] = runner;
        _runningFingerprints[entryId] = ChartStrategyLiveExecutionFingerprint.Compute(entry);
        EnsureMarketListener();
        EnsureSessionFlushTimer();
        PersistVirtualPosition(entryId, runner);
        return runner.GetStatus();
    }

    public Task StopAsync(string entryId)
    {
        _runningFingerprints.TryRemove(entryId, out _);
        if (_runners.TryRemove(entryId, out var runner))
        {
            PersistVirtualPosition(entryId, runner);
            runner.Dispose();
        }

        return Task.CompletedTask;
    }

    internal void OnVirtualPositionUpdated(string entryId, ChartLiveStrategyRunner runner) =>
        PersistVirtualPosition(entryId, runner);

    public void Dispose()
    {
        _marketListener?.Dispose();
        _sessionFlushTimer?.Dispose();
        foreach (var id in _runners.Keys.ToArray())
        {
            StopAsync(id).GetAwaiter().GetResult();
        }
    }

    private async Task SyncRunnersAfterSaveAsync(
        ChartStrategyListDocument previous,
        ChartStrategyListDocument saved,
        CancellationToken cancellationToken)
    {
        foreach (var entry in saved.Entries)
        {
            var prev = previous.Entries.FirstOrDefault(e => string.Equals(e.Id, entry.Id, StringComparison.Ordinal));
            if (!entry.LiveTradingEnabled)
            {
                if (prev?.LiveTradingEnabled == true)
                {
                    await StopAsync(entry.Id).ConfigureAwait(false);
                }

                continue;
            }

            if (prev?.LiveTradingEnabled == true
                && !RequiresRestart(prev, entry)
                && _runners.ContainsKey(entry.Id))
            {
                continue;
            }

            try
            {
                await StartAsync(entry.Id, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await RollbackEntryLiveEnabledAsync(entry.Id, prev?.LiveTradingEnabled ?? false).ConfigureAwait(false);
                throw;
            }
        }
    }

    private async Task RollbackFailedLiveEnableAsync(
        ChartStrategyListDocument saved,
        ChartStrategyListDocument previous)
    {
        foreach (var entry in saved.Entries)
        {
            var prev = previous.Entries.FirstOrDefault(e => string.Equals(e.Id, entry.Id, StringComparison.Ordinal));
            if (entry.LiveTradingEnabled && entry.LiveTradingEnabled != (prev?.LiveTradingEnabled ?? false))
            {
                await RollbackEntryLiveEnabledAsync(entry.Id, prev?.LiveTradingEnabled ?? false).ConfigureAwait(false);
            }
        }
    }

    private Task RollbackEntryLiveEnabledAsync(string entryId, bool liveTradingEnabled)
    {
        var document = _strategies.LoadDocument();
        var entry = document.Entries.FirstOrDefault(e => string.Equals(e.Id, entryId, StringComparison.Ordinal));
        if (entry is null)
        {
            return Task.CompletedTask;
        }

        entry.LiveTradingEnabled = liveTradingEnabled;
        _strategies.SaveDocument(document);
        return Task.CompletedTask;
    }

    private static bool RequiresRestart(ChartStrategyEntry? previous, ChartStrategyEntry next)
    {
        if (previous is null)
        {
            return true;
        }

        return !string.Equals(
            ChartStrategyLiveExecutionFingerprint.Compute(previous),
            ChartStrategyLiveExecutionFingerprint.Compute(next),
            StringComparison.Ordinal);
    }

    private async Task<ChartLiveStrategyRunner> CreateAndStartRunnerAsync(
        ChartStrategyEntry entry,
        CancellationToken cancellationToken)
    {
        var account = new AccountId(entry.AccountId!);
        var strategy = _catalog.Create(entry.StrategyId, entry.StrategyParameters) as StrategyBase
            ?? throw new InvalidOperationException($"Strategy '{entry.StrategyId}' is not a StrategyBase implementation.");
        strategy.MaxBarsBack = entry.MaxBarsBack;
        HydratePositions(entry, strategy);

        var kernel = _trading.TryGetActiveKernel()
            ?? throw new InvalidOperationException("No active trading kernel.");
        var router = new StrategyLiveOrderRouter(
            new StrategyOrderRouterContext(
                account,
                new StrategyId(entry.StrategyId),
                entry.InstrumentId,
                entry.ContinuousRolloverEnabled,
                entry.RolloverDaysBeforeSettlement,
                entry.ExecutionInstrumentId,
                entry.QuantityMultiplier,
                entry.VirtualPositionManagementEnabled,
                entry.ExecutionMode),
            _rollover,
            _virtualPositions,
            async (request, ct) =>
            {
                var result = await _trading.SubmitManualOrderAsync(request, ct).ConfigureAwait(false);
                if (!result.Accepted)
                {
                    return StrategyOrderSubmitResult.Failure(result.ErrorCode, result.Message);
                }

                return ChartLiveKernelOrderFill.Resolve(kernel.Execution.GetOrder(new OrderId(result.OrderId!)), request.Quantity);
            },
            (symbol, tradingDay) =>
            {
                var asOf = new DateTimeOffset(
                    tradingDay.ToDateTime(new TimeOnly(12, 0)),
                    TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei").GetUtcOffset(tradingDay.ToDateTime(TimeOnly.MinValue))).ToUniversalTime();
                var brokerClientId = _trading is TradingApplicationService tas
                    ? tas.TryGetExecutionClientId(account)?.Value
                    : null;
                return SymbolSettingsExecutionHelper.TryResolveExecutableInstrumentIdWithBrokerMapping(
                    _symbolMappings,
                    brokerClientId,
                    _symbolSettings,
                    symbol,
                    asOf,
                    metricsCatalog: _dataCatalog);
            });

        var context = new StrategyContext(
            kernel.Clock,
            kernel.MarketData,
            kernel.Portfolio,
            (instrumentId, dataType) => _ = _trading.SubscribeMarketDataAsync(account, instrumentId, dataType, CancellationToken.None),
            request =>
            {
                kernel.Post(new SubmitOrderCommand
                {
                    Request = request,
                    CorrelationId = Guid.NewGuid(),
                    CommandTimestampNs = kernel.Clock.UtcNowNs,
                });
            },
            orderId =>
            {
                kernel.Post(new CancelOrderCommand
                {
                    OrderId = orderId,
                    CorrelationId = Guid.NewGuid(),
                    CommandTimestampNs = kernel.Clock.UtcNowNs,
                });
            });

        var runner = new ChartLiveStrategyRunner(
            entry.Id,
            strategy,
            entry,
            router,
            context,
            _holidays,
            onPositionPersist: id =>
            {
                if (_runners.TryGetValue(id, out var liveRunner))
                {
                    OnVirtualPositionUpdated(id, liveRunner);
                }
            });
        await RegisterMarketDataAsync(entry, account, kernel, cancellationToken).ConfigureAwait(false);
        var loader = _strategies.CreateBarHistoricalLoader();
        await runner.WarmupAsync(loader, cancellationToken).ConfigureAwait(false);
        return runner;
    }

    private void HydratePositions(ChartStrategyEntry entry, StrategyBase strategy)
    {
        if (!entry.VirtualPositionManagementEnabled)
        {
            return;
        }

        var saved = entry.VirtualPosition;
        var net = saved?.NetQuantity ?? 0;
        var avg = saved?.AvgEntryPrice ?? 0m;
        _virtualPositions.Set(entry.Id, new VirtualPositionState(net, avg));
        strategy.RestorePositionSnapshot(ToSnapshot(saved, net, avg));
    }

    private static Strategy.StrategyPositionSnapshot ToSnapshot(
        ChartVirtualPositionDto? saved,
        int net,
        decimal avg) =>
        new(
            net,
            avg,
            saved?.EntryTimestampNs,
            saved?.EntryBarIndex ?? -1,
            saved?.StopLossPoints ?? 0,
            saved?.ProfitTargetPoints ?? 0,
            saved?.TrailingStopPoints ?? 0,
            saved?.PeakFavorablePrice ?? 0,
            saved?.TroughFavorablePrice ?? 0,
            saved?.RestoredPositionPending ?? net != 0);

    private async Task RegisterMarketDataAsync(
        ChartStrategyEntry entry,
        AccountId account,
        ITradingKernel kernel,
        CancellationToken cancellationToken)
    {
        if (kernel.DataEngine is not QuantTrading.DataEngine.DataEngine dataEngine)
        {
            return;
        }

        async Task RegisterSeries(string symbol, string interval, string session)
        {
            var physical = SymbolSettingsExecutionHelper.TryResolveMarketDataInstrumentId(
                _symbolSettings,
                symbol,
                DateTimeOffset.UtcNow,
                _dataCatalog) ?? symbol;
            if (!string.Equals(physical, symbol, StringComparison.OrdinalIgnoreCase))
            {
                _logicalByPhysicalQuote[physical] = symbol;
            }

            await _trading.SubscribeMarketDataAsync(account, new InstrumentId(physical), MarketDataType.Trade, cancellationToken)
                .ConfigureAwait(false);
            dataEngine.RegisterBarAggregation(new InstrumentId(symbol), BarAggregation.OneMinute, session, _holidays);
            if (BarAggregation.TryParseInterval(interval, out var barType, out _))
            {
                dataEngine.RegisterBarAggregation(new InstrumentId(symbol), barType, session, _holidays);
            }
        }

        await RegisterSeries(entry.InstrumentId, entry.BarType, entry.Session).ConfigureAwait(false);
        foreach (var reference in entry.ReferenceSeries ?? [])
        {
            await RegisterSeries(reference.InstrumentId, reference.BarType, reference.Session)
                .ConfigureAwait(false);
        }
    }

    private ChartStrategyEntry LoadEntry(string entryId)
    {
        var document = _strategies.LoadDocument();
        return document.Entries.FirstOrDefault(e => string.Equals(e.Id, entryId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Strategy entry '{entryId}' was not found.");
    }

    private void EnsureMarketListener()
    {
        if (_marketListener is not null)
        {
            return;
        }

        if (_trading is not TradingApplicationService tradingApp)
        {
            throw new InvalidOperationException("Market data listeners require TradingApplicationService.");
        }

        _marketListener = tradingApp.AddMarketDataListener(evt =>
        {
            if (evt is not TradeMarketDataEvent trade || trade.Trade.IsTrial)
            {
                return;
            }

            var tick = trade.Trade;
            if (_logicalByPhysicalQuote.TryGetValue(tick.InstrumentId.Value, out var logical))
            {
                tick = tick with { InstrumentId = new InstrumentId(logical) };
            }

            foreach (var runner in _runners.Values)
            {
                runner.OnTrade(tick);
            }
        });
    }

    private void EnsureSessionFlushTimer()
    {
        if (_sessionFlushTimer is not null)
        {
            return;
        }

        _sessionFlushTimer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        _sessionFlushTask = Task.Run(async () =>
        {
            while (await _sessionFlushTimer.WaitForNextTickAsync().ConfigureAwait(false))
            {
                var ns = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
                foreach (var pair in _runners)
                {
                    pair.Value.OnSessionFlushTick(ns);
                    if (pair.Value.GetStatus().VirtualNetQuantity != 0)
                    {
                        OnVirtualPositionUpdated(pair.Key, pair.Value);
                    }
                }
            }
        });
    }

    private void PersistVirtualPosition(string entryId, ChartLiveStrategyRunner runner)
    {
        var status = runner.GetStatus();
        var snapshot = runner.ExportPositionSnapshot();
        var document = _strategies.LoadDocument();
        var entry = document.Entries.FirstOrDefault(e => string.Equals(e.Id, entryId, StringComparison.Ordinal));
        if (entry is null)
        {
            return;
        }

        entry.VirtualPosition = new ChartVirtualPositionDto
        {
            NetQuantity = status.VirtualNetQuantity,
            AvgEntryPrice = status.VirtualAvgEntryPrice,
            EntryTimestampNs = snapshot.EntryTimestampNs,
            EntryBarIndex = snapshot.EntryBarIndex,
            StopLossPoints = snapshot.StopLossPoints,
            ProfitTargetPoints = snapshot.ProfitTargetPoints,
            TrailingStopPoints = snapshot.TrailingStopPoints,
            PeakFavorablePrice = snapshot.PeakFavorablePrice,
            TroughFavorablePrice = snapshot.TroughFavorablePrice,
            RestoredPositionPending = snapshot.RestoredPositionPending,
        };
        _ = _strategies.SaveDocument(document);
    }
}