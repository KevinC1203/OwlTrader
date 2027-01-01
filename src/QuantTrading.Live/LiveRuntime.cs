namespace QuantTrading.Live;

using QuantTrading.Abstractions;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Core.Clock;
using QuantTrading.Core.Kernel;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.Persistence;
using QuantTrading.Portfolio;
using QuantTrading.Risk;
using QuantTrading.TradingCalendar;

public sealed record LiveTradingConfigPaths
{
    public required string InstrumentsConfigPath { get; init; }

    public required string RiskLimitsPath { get; init; }

    public required string HolidayCalendarPath { get; init; }
}

public sealed class LiveRuntimeConfig
{
    public required LiveTradingConfigPaths ConfigPaths { get; init; }

    public required string EventJournalDbPath { get; init; }

    public required AccountId AccountId { get; init; }

    public Func<TradingSessionKind>? SessionKind { get; init; }

    public ExecutionReconciliationOptions? ReconciliationOptions { get; init; }
}

public sealed class LiveRuntime : IAsyncDisposable
{
    private readonly TradingKernel _kernel;
    private readonly FubonFixtureMarketDataAdapter? _marketData;
    private readonly IBrokerPositionQuery? _brokerPositionQuery;
    private readonly CancellationTokenSource _cts = new();

    private LiveRuntime(TradingKernel kernel, FubonFixtureMarketDataAdapter? marketData, IBrokerPositionQuery? brokerPositionQuery)
    {
        _kernel = kernel;
        _marketData = marketData;
        _brokerPositionQuery = brokerPositionQuery;
    }

    private LiveRuntime(TradingKernel kernel, IBrokerPositionQuery? brokerPositionQuery)
        : this(kernel, null, brokerPositionQuery)
    {
    }

    public ITradingKernel Kernel => _kernel;

    public static LiveRuntime CreateFromConfig(
        LiveRuntimeConfig config,
        IExecutionClient executionClient,
        IStrategy strategy,
        IBrokerOrderQuery? brokerOrderQuery = null,
        IBrokerPositionQuery? brokerPositionQuery = null,
        IAccountBindingCatalog? accountCatalog = null,
        bool requireAccountIdOnOrders = false,
        IMarginRiskSnapshotProvider? marginRiskSnapshotProvider = null,
        IAccountRiskLimitsProvider? accountRiskLimitsProvider = null,
        Func<TradingSessionKind>? sessionKind = null)
    {
        ValidateLiveConfigOrThrow(config.ConfigPaths);
        var riskDocument = RiskLimitsFile.LoadRequired(config.ConfigPaths.RiskLimitsPath);
        var riskLimits = riskDocument.ToRiskLimits();
        var specs = TaifexInstrumentSpecificationSource.LoadFromFile(config.ConfigPaths.InstrumentsConfigPath);
        var holidays = TaifexHolidayCalendar.LoadFromFile(config.ConfigPaths.HolidayCalendarPath);
        var calendar = new TaifexTradingCalendar(holidays);
        var rollover = TaifexContractRollover.Load(config.ConfigPaths.InstrumentsConfigPath, holidays);
        var outrightResolver = new TaifexOutrightInstrumentResolver(rollover);
        var journal = new SqliteTradingEventJournal(config.EventJournalDbPath);
        var reconciliationOptions = config.ReconciliationOptions ?? ExecutionReconciliationOptions.GovernanceDefault;
        var liveClock = new LiveClock();
        var defaultSchedule = ProductSessionSchedule.FromTaifexStrings(["08:45", "13:45"], ["15:00", "05:00"]);
        Func<TradingSessionKind> resolvedSessionKind = sessionKind ?? config.SessionKind ?? (() =>
            calendar.GetSessionKind(
                new UtcNanoseconds(liveClock.UtcNowNs),
                defaultSchedule));

        var kernel = TradingKernel.Create(new TradingKernelOptions
        {
            Clock = liveClock,
            AccountId = config.AccountId,
            RiskLimits = riskLimits,
            AccountRiskLimitsProvider = accountRiskLimitsProvider,
            ShutdownToken = CancellationToken.None,
            ExecutionClient = executionClient,
            EventJournal = journal,
            InstrumentSpecifications = specs,
            OutrightInstrumentResolver = outrightResolver,
            TradingDay = () => calendar.GetTradingDate(new UtcNanoseconds(liveClock.UtcNowNs)),
            SessionKind = resolvedSessionKind,
            RequireVerifiedProducts = true,
            BrokerOrderQuery = brokerOrderQuery,
            ReconciliationOptions = reconciliationOptions,
            AccountCatalog = accountCatalog,
            RequireAccountIdOnOrders = requireAccountIdOnOrders,
            MarginRiskSnapshotProvider = marginRiskSnapshotProvider,
        });
        kernel.RiskEngine.DisableTrading("Live startup reconciliation required.");
        kernel.AttachStrategy(strategy);
        if (kernel.DataEngine is QuantTrading.DataEngine.DataEngine dataEngine)
        {
            dataEngine.ConfigureTaifexHolidays(holidays);
        }

        return new LiveRuntime(kernel, brokerPositionQuery);
    }

    public static LiveRuntime Create(
        IStrategy strategy,
        RiskLimits riskLimits,
        IEnumerable<MarketDataEvent> scriptedMarketEvents)
    {
        TradingKernel? kernelRef = null;
        var events = scriptedMarketEvents.ToList();
        var marketData = new FubonFixtureMarketDataAdapter(
            _ => Replay(events),
            e => kernelRef!.Post(e));

        var execution = new FubonFixtureExecutionAdapter(e => kernelRef!.Post(e));

        var kernel = TradingKernel.Create(new TradingKernelOptions
        {
            Clock = new LiveClock(),
            AccountId = new AccountId("live"),
            RiskLimits = riskLimits,
            ShutdownToken = CancellationToken.None,
            ExecutionClient = execution,
        });
        kernelRef = kernel;
        foreach (var marketEvent in events)
        {
            switch (marketEvent)
            {
                case TradeMarketDataEvent tradeEvent:
                    kernel.DataEngine.Subscribe(tradeEvent.Trade.InstrumentId, MarketDataType.Trade);
                    break;
                case QuoteMarketDataEvent quoteEvent:
                    kernel.DataEngine.Subscribe(quoteEvent.Quote.InstrumentId, MarketDataType.Quote);
                    break;
                case BarMarketDataEvent barEvent:
                    kernel.DataEngine.Subscribe(barEvent.Bar.InstrumentId, MarketDataType.Bar);
                    break;
            }
        }

        kernel.RiskEngine.DisableTrading("Live startup reconciliation required.");
        kernel.AttachStrategy(strategy);
        return new LiveRuntime(kernel, marketData, null);
    }

    public async Task<bool> TryCompleteStartupReconciliationAsync(CancellationToken cancellationToken)
    {
        if (_brokerPositionQuery is null)
        {
            return false;
        }

        var result = await _kernel.ReconcilePositionsAsync(_brokerPositionQuery, cancellationToken).ConfigureAwait(false);
        if (result.IsAligned)
        {
            _kernel.RiskEngine.EnableTrading();
        }

        return result.IsAligned;
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await _kernel.StartAsync(cancellationToken).ConfigureAwait(false);
        if (_marketData is null)
        {
            throw new InvalidOperationException("Fixture market data is not configured for this runtime.");
        }

        await _marketData.PumpAsync(cancellationToken).ConfigureAwait(false);
        await _kernel.FlushAsync(cancellationToken).ConfigureAwait(false);
        _kernel.DetachStrategy();
        await _kernel.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    public void EnableTradingAfterReconcile() => _kernel.RiskEngine.EnableTrading();

    public ValueTask DisposeAsync() => _kernel.DisposeAsync();

    private static void ValidateLiveConfigOrThrow(LiveTradingConfigPaths paths)
    {
        var instruments = TaifexInstrumentConfigValidator.ValidateFile(
            paths.InstrumentsConfigPath,
            requireVerifiedForLive: false);
        if (!instruments.IsValid)
        {
            throw new InvalidOperationException(
                "Live startup blocked: instrument config invalid. "
                + string.Join(" ", instruments.Errors));
        }

        _ = RiskLimitsFile.LoadRequired(paths.RiskLimitsPath);
        _ = TaifexHolidayCalendar.LoadFromFile(paths.HolidayCalendarPath);
    }

    private static async IAsyncEnumerable<MarketDataEvent> Replay(IReadOnlyList<MarketDataEvent> events)
    {
        foreach (var e in events)
        {
            yield return e;
            await Task.Yield();
        }
    }
}