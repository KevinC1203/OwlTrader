namespace QuantTrading.Charts;

using System.Collections.Concurrent;
using QuantTrading.Abstractions;
using QuantTrading.Application;
using QuantTrading.Backtest.BarHistorical;
using QuantTrading.DataCatalog;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy;
using QuantTrading.Strategy.Live;
using QuantTrading.TradingCalendar;

public sealed class ChartStrategyLiveService : IDisposable
{
    private readonly TradingApplicationService _trading;
    private readonly StrategyCatalog _catalog;
    private readonly ParquetDataCatalog _dataCatalog;
    private readonly ChartStrategyService _strategies;
    private readonly TaifexContractRollover _rollover;
    private readonly ConcurrentDictionary<string, ChartLiveStrategyRunner> _runners = new();
    private readonly ConcurrentDictionary<string, IDisposable> _tradeSubscriptions = new();
    private IDisposable? _marketListener;

    public ChartStrategyLiveService(
        TradingApplicationService trading,
        StrategyCatalog catalog,
        ParquetDataCatalog dataCatalog,
        ChartStrategyService strategies,
        string instrumentsConfigPath,
        string holidayCalendarPath)
    {
        _trading = trading;
        _catalog = catalog;
        _dataCatalog = dataCatalog;
        _strategies = strategies;
        var holidays = TaifexHolidayCalendar.LoadFromFile(holidayCalendarPath);
        _rollover = TaifexContractRollover.Load(instrumentsConfigPath, holidays);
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

    public async Task<ChartLiveStrategyStatus> StartAsync(string entryId, CancellationToken cancellationToken)
    {
        await StopAsync(entryId).ConfigureAwait(false);
        var document = _strategies.LoadDocument();
        var entry = document.Entries.FirstOrDefault(e => string.Equals(e.Id, entryId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Strategy entry '{entryId}' was not found.");
        if (!entry.LiveTradingEnabled)
        {
            throw new InvalidOperationException("Live trading is not enabled for this strategy entry.");
        }

        if (string.IsNullOrWhiteSpace(entry.AccountId))
        {
            throw new InvalidOperationException("AccountId is required for live trading.");
        }

        if (!_trading.IsRuntimeActive)
        {
            throw new InvalidOperationException("Trading runtime is not started. Start live runtime before enabling strategy live trading.");
        }

        var account = new AccountId(entry.AccountId);
        var strategy = _catalog.Create(entry.StrategyId, entry.StrategyParameters) as StrategyBase
            ?? throw new InvalidOperationException($"Strategy '{entry.StrategyId}' is not a StrategyBase implementation.");
        strategy.MaxBarsBack = entry.MaxBarsBack;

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
            async (request, ct) =>
            {
                var result = await _trading.SubmitManualOrderAsync(request, ct).ConfigureAwait(false);
                if (!result.Accepted)
                {
                    throw new InvalidOperationException(result.Message ?? result.ErrorCode ?? "Order rejected.");
                }
            });

        var kernel = _trading.TryGetActiveKernel()
            ?? throw new InvalidOperationException("No active trading kernel.");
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

        var runner = new ChartLiveStrategyRunner(entryId, strategy, entry, router, context);
        var instruments = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { entry.InstrumentId };
        foreach (var r in entry.ReferenceSeries ?? [])
        {
            instruments.Add(r.InstrumentId);
        }

        foreach (var symbol in instruments)
        {
            var instrument = new InstrumentId(symbol);
            await _trading.SubscribeMarketDataAsync(account, instrument, MarketDataType.Trade, cancellationToken)
                .ConfigureAwait(false);
            if (kernel.DataEngine is QuantTrading.DataEngine.DataEngine dataEngine)
            {
                dataEngine.RegisterBarAggregation(instrument, BarAggregation.OneMinute, entry.Session);
                if (BarAggregation.TryParseInterval(entry.BarType, out var barType, out _))
                {
                    dataEngine.RegisterBarAggregation(instrument, barType, entry.Session);
                }
            }
        }

        EnsureMarketListener();
        _runners[entryId] = runner;
        var loader = new BarHistoricalLoader(_dataCatalog);
        await runner.WarmupAsync(loader, cancellationToken).ConfigureAwait(false);
        SaveVirtualPosition(document, entryId, runner.GetStatus());
        return runner.GetStatus();
    }

    public Task StopAsync(string entryId)
    {
        if (_runners.TryRemove(entryId, out var runner))
        {
            runner.Dispose();
        }

        if (_tradeSubscriptions.TryRemove(entryId, out var sub))
        {
            sub.Dispose();
        }

        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _marketListener?.Dispose();
        foreach (var id in _runners.Keys.ToArray())
        {
            StopAsync(id).GetAwaiter().GetResult();
        }
    }

    private void EnsureMarketListener()
    {
        if (_marketListener is not null)
        {
            return;
        }

        _marketListener = _trading.AddMarketDataListener(evt =>
        {
            if (evt is not TradeMarketDataEvent trade || trade.Trade.IsTrial)
            {
                return;
            }

            foreach (var runner in _runners.Values)
            {
                runner.OnTrade(trade.Trade);
            }
        });
    }

    private void SaveVirtualPosition(ChartStrategyListDocument document, string entryId, ChartLiveStrategyStatus status)
    {
        var entry = document.Entries.FirstOrDefault(e => string.Equals(e.Id, entryId, StringComparison.Ordinal));
        if (entry is null)
        {
            return;
        }

        entry.VirtualPosition = new ChartVirtualPositionDto
        {
            NetQuantity = status.VirtualNetQuantity,
            AvgEntryPrice = status.VirtualAvgEntryPrice,
        };
        _strategies.SaveDocument(document);
    }
}