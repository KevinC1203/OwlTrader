namespace QuantTrading.Application;

using QuantTrading.Abstractions;
using QuantTrading.Adapters.Fubon;
using QuantTrading.BrokerRouting;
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
    private IAccountMarketDataClient? _marketDataClient;
    private IMarginRiskSnapshotProvider? _marginProvider;
    private BrokerRuntimeRegistry? _brokerRegistry;
    private bool _requireAccountIdOnOrders;

    public Task StartSimulationAsync(CancellationToken cancellationToken) =>
        StartSimulationAsync(SimulationMarketDataMode.FakeLiveWebSocket, null, SampleTrade(), cancellationToken);

    public Task StartSimulationReplayAsync(IReadOnlyList<TradeTick> trades, CancellationToken cancellationToken) =>
        StartSimulationAsync(SimulationMarketDataMode.ReplayTrades, trades, null, cancellationToken);

    public Task StartLiveAsync(CancellationToken cancellationToken)
    {
        _live?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _accountCatalog = null;
        _marketDataClient = null;
        _requireAccountIdOnOrders = false;
        _live = LiveRuntime.Create(
            new Strategies.NoOpLiveStrategy(),
            DefaultRiskLimits(),
            [SampleTradeEvent()]);
        return _live.RunAsync(cancellationToken);
    }

    public Task StartFubonNeoLiveAsync(CancellationToken cancellationToken)
    {
        var root = RepoLayout.FindRepositoryRoot();
        var paths = new MultiBrokerApplicationPaths
        {
            BrokersJsonPath = Path.Combine(root, "docs", "config", "samples", "fubon-neo", "brokers.json"),
            AccountsJsonPath = Path.Combine(root, "docs", "config", "samples", "fubon-neo", "accounts.json"),
            InstrumentsConfigPath = Path.Combine(root, "docs", "config", "instruments.taifex.json"),
            RiskLimitsPath = Path.Combine(root, "docs", "config", "risk.limits.paper.example.json"),
            HolidayCalendarPath = Path.Combine(root, "docs", "config", "taifex-holidays-2026.json"),
            EventJournalDbPath = Path.Combine(Path.GetTempPath(), $"owl-fubon-{Guid.NewGuid():N}.db"),
            LoadFubonNeoCredentialsFromEnvironment = true,
            RequireBrokerReconciliation = true,
            MarginCheckEnabled = true,
        };
        return StartMultiBrokerAsync(paths, cancellationToken);
    }

    public Task StartMultiBrokerDemoAsync(CancellationToken cancellationToken)
    {
        var root = RepoLayout.FindRepositoryRoot();
        var paths = new MultiBrokerApplicationPaths
        {
            BrokersJsonPath = Path.Combine(root, "docs", "config", "samples", "multi-broker", "brokers.json"),
            AccountsJsonPath = Path.Combine(root, "docs", "config", "samples", "multi-broker", "accounts.json"),
            InstrumentsConfigPath = Path.Combine(root, "docs", "config", "instruments.taifex.json"),
            RiskLimitsPath = Path.Combine(root, "docs", "config", "risk.limits.paper.example.json"),
            HolidayCalendarPath = Path.Combine(root, "docs", "config", "taifex-holidays-2026.json"),
            EventJournalDbPath = Path.Combine(Path.GetTempPath(), $"owl-demo-{Guid.NewGuid():N}.db"),
        };
        return StartMultiBrokerAsync(paths, cancellationToken);
    }

    public Task StartMultiBrokerAsync(MultiBrokerApplicationPaths paths, CancellationToken cancellationToken) =>
        StartMultiBrokerAsync(paths, fubonConnections: null, cancellationToken);

    public async Task StartMultiBrokerAsync(
        MultiBrokerApplicationPaths paths,
        IReadOnlyDictionary<BrokerClientId, FubonNeoConnectionOptions>? fubonConnections,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        await StopAsync(cancellationToken).ConfigureAwait(false);

        var holder = new KernelIngressHolder();
        var livePaths = new MultiBrokerLivePaths
        {
            BrokersJsonPath = paths.BrokersJsonPath,
            AccountsJsonPath = paths.AccountsJsonPath,
            EventJournalDbPath = paths.EventJournalDbPath,
            TradingPaths = new Live.LiveTradingConfigPaths
            {
                InstrumentsConfigPath = paths.InstrumentsConfigPath,
                RiskLimitsPath = paths.RiskLimitsPath,
                HolidayCalendarPath = paths.HolidayCalendarPath,
            },
        };

        fubonConnections ??= ResolveFubonConnections(paths);
        var components = MultiBrokerLiveBootstrap.Create(
            livePaths,
            new Strategies.NoOpLiveStrategy(),
            holder.PostExecution,
            holder.PostMarket,
            fubonConnections,
            marginCheckEnabled: paths.MarginCheckEnabled);

        holder.Kernel = components.Runtime.Kernel;
        _live = components.Runtime;
        _accountCatalog = components.Catalog;
        _marketDataClient = components.MarketDataRouter;
        _marginProvider = components.MarginProvider;
        _brokerRegistry = components.Registry;
        _requireAccountIdOnOrders = true;
        await _live.Kernel.StartAsync(cancellationToken).ConfigureAwait(false);
        await components.Registry.ConnectAllAsync(cancellationToken).ConfigureAwait(false);

        if (paths.RequireBrokerReconciliation)
        {
            var aligned = await _live.TryCompleteStartupReconciliationAsync(cancellationToken).ConfigureAwait(false);
            if (!aligned)
            {
                throw new InvalidOperationException(
                    "Broker position reconciliation did not align; trading remains disabled.");
            }
        }
        else
        {
            _live.EnableTradingAfterReconcile();
        }
    }

    public bool IsRuntimeActive => TryGetActiveKernel() is not null;

    public Task StartLocalLiveAsync(
        MultiBrokerApplicationPaths paths,
        Func<string, string, string?> readSecret,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(readSecret);
        var connections = DesktopFubonCredentialAssembler.BuildFromLocalConfig(
            paths.BrokersJsonPath,
            paths.AccountsJsonPath,
            readSecret);
        return StartMultiBrokerAsync(paths, connections, cancellationToken);
    }

    public Task TestLocalFubonConnectionAsync(
        string brokersJsonPath,
        string connectionRef,
        Func<string, string, string?> readSecret,
        CancellationToken cancellationToken)
    {
        var options = DesktopFubonCredentialAssembler.BuildForConnectionRef(
            brokersJsonPath,
            connectionRef,
            readSecret);
        return TestFubonConnectionAsync(options, cancellationToken);
    }

    public Task TestFubonConnectionAsync(FubonNeoConnectionOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.ValidateOrThrow();
        return Task.Run(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var session = new FubonNeoSession(options);
                session.Connect();
                session.Disconnect();
            },
            cancellationToken);
    }

    public Task<bool> ReconcileBrokerPositionsAsync(AccountId accountId, CancellationToken cancellationToken)
    {
        _ = accountId;
        var live = _live ?? throw new InvalidOperationException("Live runtime is not active.");
        return live.TryCompleteStartupReconciliationAsync(cancellationToken);
    }

    public Task<BrokerMarginSnapshot?> GetBrokerMarginSnapshotAsync(
        AccountId accountId,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var snapshot = _marginProvider?.TryGetSnapshot(accountId);
        return Task.FromResult(snapshot is null
            ? null
            : new BrokerMarginSnapshot(snapshot.Equity, snapshot.EstimatedTotalMargin));
    }

    public Task SubscribeMarketDataAsync(
        AccountId accountId,
        InstrumentId instrumentId,
        MarketDataType dataType,
        CancellationToken cancellationToken)
    {
        var client = _marketDataClient
            ?? throw new InvalidOperationException("Market data routing requires multi-broker live runtime.");
        return client.SubscribeAsync(accountId, instrumentId, dataType, cancellationToken);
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
            if (_brokerRegistry is not null)
            {
                await _brokerRegistry.DisconnectAllAsync(cancellationToken).ConfigureAwait(false);
            }

            await _live.DisposeAsync().ConfigureAwait(false);
            _live = null;
        }

        _accountCatalog = null;
        _marketDataClient = null;
        _marginProvider = null;
        _brokerRegistry = null;
        _requireAccountIdOnOrders = false;
    }

    private static IReadOnlyDictionary<BrokerClientId, FubonNeoConnectionOptions>? ResolveFubonConnections(
        MultiBrokerApplicationPaths paths)
    {
        if (!paths.LoadFubonNeoCredentialsFromEnvironment)
        {
            return null;
        }

        var loaded = BrokerConfigDocuments.LoadRequired(paths.BrokersJsonPath, paths.AccountsJsonPath);
        var fubonClientIds = loaded.Brokers
            .Where(b => !string.Equals(b.Adapter, "example", StringComparison.OrdinalIgnoreCase))
            .Select(b => b.ClientId);
        return FubonNeoConnectionLoader.LoadRequiredForBrokers(fubonClientIds);
    }

    public Task SubmitManualOrderAsync(OrderRequest request, CancellationToken cancellationToken)
    {
        if (_requireAccountIdOnOrders && request.AccountId is null)
        {
            throw new InvalidOperationException("AccountId is required for multi-account live trading.");
        }

        var kernel = TryGetActiveKernel()
            ?? throw new InvalidOperationException("No runtime is active.");
        kernel.Post(new SubmitOrderCommand
        {
            Request = request,
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = kernel.Clock.UtcNowNs,
        });
        return kernel.FlushAsync(cancellationToken);
    }

    public Task CancelManualOrderAsync(OrderId orderId, CancellationToken cancellationToken)
    {
        var kernel = TryGetActiveKernel()
            ?? throw new InvalidOperationException("No runtime is active.");
        kernel.Post(new CancelOrderCommand
        {
            OrderId = orderId,
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = kernel.Clock.UtcNowNs,
        });
        return kernel.FlushAsync(cancellationToken);
    }

    public Abstractions.ITradingKernel? TryGetActiveKernel() =>
        _simulation?.Kernel ?? _live?.Kernel;

    public IReadOnlyList<TradingAccountBinding> GetTradingAccounts() =>
        _accountCatalog?.List() ?? [];

    public IReadOnlyList<Position> GetPositions(AccountId accountId)
    {
        var kernel = TryGetActiveKernel()
            ?? throw new InvalidOperationException("No runtime is active.");
        return kernel.Portfolio.GetPositions(accountId);
    }

    public AccountSnapshot? GetAccountSnapshot(AccountId accountId)
    {
        var kernel = TryGetActiveKernel()
            ?? throw new InvalidOperationException("No runtime is active.");
        return kernel.Portfolio.GetAccount(accountId);
    }

    public IReadOnlyList<Order> GetOpenOrders(AccountId accountId)
    {
        var kernel = TryGetActiveKernel()
            ?? throw new InvalidOperationException("No runtime is active.");
        return kernel.Execution is ExecutionEngine engine
            ? engine.GetOpenOrders(accountId)
            : kernel.Execution.GetOpenOrders().Where(o => o.AccountId == accountId).ToList();
    }

    public IReadOnlyList<Order> GetOrdersWithFills(AccountId accountId)
    {
        var kernel = TryGetActiveKernel();
        if (kernel is null)
        {
            return [];
        }

        if (kernel.Execution is ExecutionEngine engine)
        {
            return engine.GetAllOrders(accountId)
                .Where(o => o.FilledQuantity.Value > 0)
                .OrderByDescending(o => o.UpdatedTimestamp.Value)
                .ToList();
        }

        return kernel.Execution.GetOpenOrders()
            .Where(o => o.AccountId == accountId && o.FilledQuantity.Value > 0)
            .OrderByDescending(o => o.UpdatedTimestamp.Value)
            .ToList();
    }

    private async Task StartSimulationAsync(
        SimulationMarketDataMode mode,
        IReadOnlyList<TradeTick>? trades,
        TradeTick? trade,
        CancellationToken cancellationToken)
    {
        await StopAsync(cancellationToken).ConfigureAwait(false);
        _simulation = SimulationRuntime.Create(
            mode,
            trades,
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