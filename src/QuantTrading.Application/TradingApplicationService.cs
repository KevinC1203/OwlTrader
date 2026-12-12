namespace QuantTrading.Application;

using QuantTrading.Abstractions;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.Live;
using QuantTrading.Live.MarketData;
using QuantTrading.Risk;

public sealed class TradingApplicationService : ITradingApplicationService
{
    private SimulationRuntime? _simulation;
    private LiveRuntime? _live;
    private IAccountBindingCatalog? _accountCatalog;
    private bool _requireAccountIdOnOrders;

    public Task StartSimulationAsync(CancellationToken cancellationToken) =>
        StartSimulationAsync(SimulationMarketDataMode.FakeLiveWebSocket, null, SampleTrade(), cancellationToken);

    public Task StartSimulationReplayAsync(IReadOnlyList<Bar> bars, CancellationToken cancellationToken) =>
        StartSimulationAsync(SimulationMarketDataMode.ReplayBars, bars, null, cancellationToken);

    public Task StartLiveAsync(CancellationToken cancellationToken)
    {
        _live?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _accountCatalog = null;
        _requireAccountIdOnOrders = false;
        _live = LiveRuntime.Create(
            new Strategies.NoOpLiveStrategy(),
            DefaultRiskLimits(),
            [SampleTradeEvent()]);
        return _live.RunAsync(cancellationToken);
    }

    public async Task StartMultiBrokerDemoAsync(CancellationToken cancellationToken)
    {
        await StopAsync(cancellationToken).ConfigureAwait(false);
        var root = RepoLayout.FindRepositoryRoot();
        var holder = new KernelIngressHolder();
        var paths = new MultiBrokerLivePaths
        {
            BrokersJsonPath = Path.Combine(root, "docs", "config", "samples", "multi-broker", "brokers.json"),
            AccountsJsonPath = Path.Combine(root, "docs", "config", "samples", "multi-broker", "accounts.json"),
            TradingPaths = new Live.LiveTradingConfigPaths
            {
                InstrumentsConfigPath = Path.Combine(root, "docs", "config", "instruments.taifex.json"),
                RiskLimitsPath = Path.Combine(root, "docs", "config", "risk.limits.paper.example.json"),
                HolidayCalendarPath = Path.Combine(root, "docs", "config", "taifex-holidays-2026.json"),
            },
            EventJournalDbPath = Path.Combine(Path.GetTempPath(), $"owl-demo-{Guid.NewGuid():N}.db"),
        };

        var components = MultiBrokerLiveBootstrap.Create(
            paths,
            new Strategies.NoOpLiveStrategy(),
            holder.PostExecution,
            holder.PostMarket,
            marginCheckEnabled: false);

        holder.Kernel = components.Runtime.Kernel;
        _live = components.Runtime;
        _accountCatalog = components.Catalog;
        _requireAccountIdOnOrders = true;
        await _live.Kernel.StartAsync(cancellationToken).ConfigureAwait(false);
        _live.EnableTradingAfterReconcile();
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_simulation is not null)
        {
            await _simulation.DisposeAsync().ConfigureAwait(false);
            _simulation = null;
        }

        if (_live is not null)
        {
            await _live.DisposeAsync().ConfigureAwait(false);
            _live = null;
        }

        _accountCatalog = null;
        _requireAccountIdOnOrders = false;
    }

    public Task SubmitManualOrderAsync(OrderRequest request, CancellationToken cancellationToken)
    {
        if (_requireAccountIdOnOrders && request.AccountId is null)
        {
            throw new InvalidOperationException("AccountId is required for multi-account live trading.");
        }

        var kernel = (_simulation?.Kernel ?? _live?.Kernel)
            ?? throw new InvalidOperationException("No runtime is active.");
        kernel.Post(new SubmitOrderCommand
        {
            Request = request,
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = kernel.Clock.UtcNowNs,
        });
        return kernel.FlushAsync(cancellationToken);
    }

    public IReadOnlyList<TradingAccountBinding> GetTradingAccounts() =>
        _accountCatalog?.List() ?? [];

    public IReadOnlyList<Position> GetPositions(AccountId accountId)
    {
        var kernel = (_simulation?.Kernel ?? _live?.Kernel)
            ?? throw new InvalidOperationException("No runtime is active.");
        return kernel.Portfolio.GetPositions(accountId);
    }

    public AccountSnapshot? GetAccountSnapshot(AccountId accountId)
    {
        var kernel = (_simulation?.Kernel ?? _live?.Kernel)
            ?? throw new InvalidOperationException("No runtime is active.");
        return kernel.Portfolio.GetAccount(accountId);
    }

    public IReadOnlyList<Order> GetOpenOrders(AccountId accountId)
    {
        var kernel = (_simulation?.Kernel ?? _live?.Kernel)
            ?? throw new InvalidOperationException("No runtime is active.");
        return kernel.Execution is ExecutionEngine engine
            ? engine.GetOpenOrders(accountId)
            : kernel.Execution.GetOpenOrders().Where(o => o.AccountId == accountId).ToList();
    }

    private async Task StartSimulationAsync(
        SimulationMarketDataMode mode,
        IReadOnlyList<Bar>? bars,
        TradeTick? trade,
        CancellationToken cancellationToken)
    {
        await StopAsync(cancellationToken).ConfigureAwait(false);
        _simulation = SimulationRuntime.Create(
            mode,
            bars,
            trade,
            new Strategies.NoOpLiveStrategy(),
            DefaultRiskLimits());
        await _simulation.RunAsync(cancellationToken).ConfigureAwait(false);
    }

    private static RiskLimits DefaultRiskLimits() =>
        new() { MaxNetPosition = 20, MaxOrderQuantity = 100 };

    private static TradeTick SampleTrade() =>
        new()
        {
            InstrumentId = new InstrumentId("TX"),
            Price = new Price(20000),
            Quantity = new Quantity(1),
            EventTimestamp = new UtcNanoseconds(1),
            ReceiveTimestamp = new UtcNanoseconds(2),
        };

    private static TradeMarketDataEvent SampleTradeEvent() =>
        new()
        {
            Envelope = new EventEnvelope
            {
                EventId = EventId.New(),
                EventTimestampNs = 1,
                ReceiveTimestampNs = 2,
                Source = "LiveFixture",
            },
            Kind = MarketDataEventKind.TradeReceived,
            Trade = SampleTrade(),
        };
}