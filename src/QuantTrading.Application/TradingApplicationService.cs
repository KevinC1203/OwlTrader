namespace QuantTrading.Application;

using QuantTrading.Abstractions;
using QuantTrading.Abstractions.RuntimeLogging;
using QuantTrading.Adapters.Fubon;
using QuantTrading.BrokerRouting;
using QuantTrading.Core.Kernel;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.Live;
using QuantTrading.Live.MarketData;
using QuantTrading.Portfolio;
using QuantTrading.Risk;

public sealed class TradingApplicationService : ITradingApplicationService
{
    private SimulationRuntime? _simulation;
    private LiveRuntime? _live;
    private IAccountBindingCatalog? _accountCatalog;
    private IAccountMarketDataClient? _marketDataClient;
    private IMarginRiskSnapshotProvider? _marginProvider;
    private BrokerRuntimeRegistry? _brokerRegistry;
    private IAccountBindingCatalog? _brokerAccountCatalog;
    private CompositeBrokerWorkingOrderQuery? _workingOrderQuery;
    private CompositeBrokerFillHistoryQuery? _fillHistoryQuery;
    private RoutingExecutionClient? _routingExecution;
    private CompositeBrokerPositionQuery? _positionQuery;
    private bool _requireAccountIdOnOrders;
    private KernelIngressHolder? _ingressHolder;
    private readonly object _orderListenerGate = new();
    private readonly List<Action<OrderEvent>> _orderEventListeners = [];

    public IRuntimeLogSink? RuntimeLogs { get; set; }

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
            new Strategies.NoOpLiveStrategy(DispatchOrderEvent),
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
        CancellationToken cancellationToken) =>
        await StartMultiBrokerAsync(paths, fubonConnections, connectAllBrokers: true, cancellationToken)
            .ConfigureAwait(false);

    public async Task StartMultiBrokerAsync(
        MultiBrokerApplicationPaths paths,
        IReadOnlyDictionary<BrokerClientId, FubonNeoConnectionOptions>? fubonConnections,
        bool connectAllBrokers,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        await StopAsync(cancellationToken).ConfigureAwait(false);

        var holder = new KernelIngressHolder();
        _ingressHolder = holder;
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
            new Strategies.NoOpLiveStrategy(DispatchOrderEvent),
            holder.PostExecution,
            holder.PostMarket,
            fubonConnections,
            marginCheckEnabled: paths.MarginCheckEnabled,
            runtimeLogs: RuntimeLogs,
            onFubonConnected: (clientId, displayName, discovered) =>
            {
                FubonNeoAccountsSynchronizer.SyncDiscoveredAccounts(
                    paths.BrokersJsonPath,
                    paths.AccountsJsonPath,
                    clientId,
                    displayName,
                    discovered);
                var reloaded = BrokerConfigDocuments.LoadRequired(paths.BrokersJsonPath, paths.AccountsJsonPath);
                _accountCatalog?.ReplaceBindingsForClient(clientId, reloaded.Accounts.Where(a => a.ExecutionClientId == clientId || a.DataClientId == clientId).ToList());
            });

        holder.Kernel = components.Runtime.Kernel;
        _live = components.Runtime;
        _accountCatalog = components.Catalog;
        _marketDataClient = components.MarketDataRouter;
        _marginProvider = components.MarginProvider;
        _brokerRegistry = components.Registry;
        _brokerAccountCatalog = components.Catalog;
        _workingOrderQuery = components.Registry.CreateCompositeWorkingOrderQuery(components.Catalog);
        _fillHistoryQuery = components.Registry.CreateCompositeFillHistoryQuery(components.Catalog);
        _routingExecution = components.Registry.CreateRoutingExecutionClient(components.Catalog);
        _positionQuery = components.Registry.CreateCompositePositionQuery(components.Catalog);
        _requireAccountIdOnOrders = true;
        await _live.Kernel.StartAsync(cancellationToken).ConfigureAwait(false);
        if (connectAllBrokers)
        {
            await components.Registry.ConnectAllAsync(cancellationToken).ConfigureAwait(false);
            await CompleteStartupReconciliationAsync(paths, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            _live.EnableTradingAfterReconcile();
        }
    }

    public Task ConnectBrokerClientAsync(BrokerClientId clientId, CancellationToken cancellationToken)
    {
        var registry = _brokerRegistry
            ?? throw new InvalidOperationException("Multi-broker runtime is not active.");
        return registry.ConnectClientAsync(clientId, cancellationToken);
    }

    public Task DisconnectBrokerClientAsync(BrokerClientId clientId, CancellationToken cancellationToken)
    {
        var registry = _brokerRegistry
            ?? throw new InvalidOperationException("Multi-broker runtime is not active.");
        return registry.DisconnectClientAsync(clientId, cancellationToken);
    }

    public BrokerClientId? TryGetExecutionClientId(AccountId accountId)
    {
        if (_brokerAccountCatalog?.TryResolve(accountId, out var binding) == true)
        {
            return binding.ExecutionClientId;
        }

        return null;
    }

    private async Task CompleteStartupReconciliationAsync(
        MultiBrokerApplicationPaths paths,
        CancellationToken cancellationToken)
    {
        if (_live is null)
        {
            return;
        }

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

    public bool IsMultiBrokerLiveRuntimeActive =>
        _live is not null && _marketDataClient is not null && _ingressHolder is not null;

    public Task<IReadOnlyList<BrokerWorkingOrderSnapshot>> QueryBrokerWorkingOrdersAsync(
        AccountId accountId,
        CancellationToken cancellationToken) =>
        _workingOrderQuery is null
            ? Task.FromResult<IReadOnlyList<BrokerWorkingOrderSnapshot>>([])
            : _workingOrderQuery.QueryWorkingOrdersAsync(accountId, cancellationToken);

    public Task<IReadOnlyList<Fill>> QueryBrokerRecentFillsAsync(
        AccountId accountId,
        CancellationToken cancellationToken) =>
        _fillHistoryQuery is null
            ? Task.FromResult<IReadOnlyList<Fill>>([])
            : _fillHistoryQuery.QueryRecentFillsAsync(accountId, cancellationToken);


    public Task StartLocalLiveAsync(
        MultiBrokerApplicationPaths paths,
        Func<string, string, string?> readSecret,
        CancellationToken cancellationToken) =>
        StartLocalLiveAsync(paths, readSecret, connectAllBrokers: true, cancellationToken);

    public Task StartLocalLiveAsync(
        MultiBrokerApplicationPaths paths,
        Func<string, string, string?> readSecret,
        bool connectAllBrokers,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(readSecret);
        var connections = DesktopFubonCredentialAssembler.BuildFromLocalConfig(
            paths.BrokersJsonPath,
            paths.AccountsJsonPath,
            readSecret);
        return StartMultiBrokerAsync(paths, connections, connectAllBrokers, cancellationToken);
    }

    public Task<IReadOnlyList<FubonNeoDiscoveredAccountSummary>> TestLocalFubonConnectionAsync(
        string brokersJsonPath,
        string accountsJsonPath,
        string connectionRef,
        BrokerClientId clientId,
        string displayName,
        Func<string, string, string?> readSecret,
        CancellationToken cancellationToken)
    {
        var options = DesktopFubonCredentialAssembler.BuildForConnectionRef(
            brokersJsonPath,
            connectionRef,
            readSecret);
        return TestFubonConnectionAsync(brokersJsonPath, accountsJsonPath, clientId, displayName, options, cancellationToken);
    }

    public Task<IReadOnlyList<FubonNeoDiscoveredAccountSummary>> TestFubonConnectionAsync(
        string brokersJsonPath,
        string accountsJsonPath,
        BrokerClientId clientId,
        string displayName,
        FubonNeoConnectionOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.ValidateOrThrow();
        return Task.Run(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var session = new FubonNeoSession(options);
                session.Connect();
                var discovered = session.DiscoveredAccounts;
                session.Disconnect();
                return FubonNeoAccountsSynchronizer.SyncDiscoveredAccounts(
                    brokersJsonPath,
                    accountsJsonPath,
                    clientId,
                    displayName,
                    discovered);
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

    public Task UnsubscribeMarketDataAsync(
        AccountId accountId,
        InstrumentId instrumentId,
        MarketDataType dataType,
        CancellationToken cancellationToken)
    {
        var client = _marketDataClient;
        return client is null
            ? Task.CompletedTask
            : client.UnsubscribeAsync(accountId, instrumentId, dataType, cancellationToken);
    }

    public IDisposable AddOrderEventListener(Action<OrderEvent> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        lock (_orderListenerGate)
        {
            _orderEventListeners.Add(listener);
        }

        return new OrderEventListenerRegistration(() =>
        {
            lock (_orderListenerGate)
            {
                _orderEventListeners.Remove(listener);
            }
        });
    }

    public MarketDataPoolHealthSnapshot? TryGetMarketDataPoolHealth() =>
        _brokerRegistry is null
            ? null
            : AggregateMarketDataPoolHealth(_brokerRegistry.GetMarketDataClients());

    public static MarketDataPoolHealthSnapshot? AggregateMarketDataPoolHealth(IEnumerable<IDataClient> clients)
    {
        ArgumentNullException.ThrowIfNull(clients);
        List<MarketDataPoolHealthSnapshot>? snapshots = null;
        foreach (var client in clients)
        {
            if (client is IMarketDataPoolHealthProvider provider)
            {
                snapshots ??= [];
                snapshots.Add(provider.GetMarketDataPoolHealth());
            }
        }

        if (snapshots is null || snapshots.Count == 0)
        {
            return null;
        }

        if (snapshots.Count == 1)
        {
            return snapshots[0];
        }

        var activeShards = 0;
        var maxShards = 0;
        var totalSubscriptions = 0;
        var capacitySubscriptions = 0;
        var shards = new List<MarketDataShardHealthSnapshot>();
        var nextIndex = 0;
        foreach (var snapshot in snapshots)
        {
            activeShards += snapshot.ActiveShards;
            maxShards += snapshot.MaxShards;
            totalSubscriptions += snapshot.TotalSubscriptions;
            capacitySubscriptions += snapshot.CapacitySubscriptions;
            foreach (var shard in snapshot.Shards)
            {
                shards.Add(shard with { ShardIndex = nextIndex++ });
            }
        }

        return new MarketDataPoolHealthSnapshot(
            ActiveShards: activeShards,
            MaxShards: maxShards,
            TotalSubscriptions: totalSubscriptions,
            CapacitySubscriptions: capacitySubscriptions,
            Shards: shards);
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
        _brokerAccountCatalog = null;
        _workingOrderQuery = null;
        _fillHistoryQuery = null;
        _routingExecution = null;
        _positionQuery = null;
        _requireAccountIdOnOrders = false;
        _ingressHolder = null;
    }

    public IDisposable AddMarketDataListener(Action<MarketDataEvent> listener)
    {
        if (_ingressHolder is null)
        {
            throw new InvalidOperationException("Market data listeners require an active multi-broker live runtime.");
        }

        return _ingressHolder.AddMarketDataListener(listener);
    }

    private void DispatchOrderEvent(OrderEvent orderEvent)
    {
        Action<OrderEvent>[] snapshot;
        lock (_orderListenerGate)
        {
            if (_orderEventListeners.Count == 0)
            {
                return;
            }

            snapshot = _orderEventListeners.ToArray();
        }

        foreach (var listener in snapshot)
        {
            try
            {
                listener(orderEvent);
            }
#pragma warning disable CA1031 // Listener failure must not disrupt TradingKernel order event processing.
            catch (Exception)
#pragma warning restore CA1031
            {
            }
        }
    }

    private sealed class OrderEventListenerRegistration(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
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

    public async Task<ManualTradingResult> SubmitManualOrderAsync(
        OrderRequest request,
        CancellationToken cancellationToken)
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
        await kernel.FlushAsync(cancellationToken).ConfigureAwait(false);
        return ResolveManualOrderResult(kernel, request);
    }

    public async Task<ManualTradingResult> CancelManualOrderAsync(
        OrderId orderId,
        AccountId accountId,
        CancellationToken cancellationToken)
    {
        var kernel = TryGetActiveKernel()
            ?? throw new InvalidOperationException("No runtime is active.");
        var existing = kernel.Execution.GetOrder(orderId);
        if (existing is null)
        {
            return await TryCancelBrokerOnlyOrderAsync(orderId, accountId, cancellationToken).ConfigureAwait(false);
        }

        kernel.Post(new CancelOrderCommand
        {
            OrderId = orderId,
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = kernel.Clock.UtcNowNs,
        });
        await kernel.FlushAsync(cancellationToken).ConfigureAwait(false);
        var updated = kernel.Execution.GetOrder(orderId);
        if (updated is null)
        {
            return ManualTradingResult.Reject("ORDER_NOT_FOUND", "Order disappeared after cancel.");
        }

        return updated.Status switch
        {
            OrderStatus.PendingCancel or OrderStatus.Canceled => ManualTradingResult.Accept(orderId.Value),
            OrderStatus.Denied or OrderStatus.Rejected =>
                ManualTradingResult.Reject("CANCEL_REJECTED", updated.RejectReason ?? updated.Status.ToString()),
            _ => ManualTradingResult.Accept(orderId.Value),
        };
    }

    public async Task<ManualTradingResult> ModifyManualOrderAsync(
        OrderId orderId,
        AccountId accountId,
        OrderModification modification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modification);
        var kernel = TryGetActiveKernel()
            ?? throw new InvalidOperationException("No runtime is active.");
        var existing = kernel.Execution.GetOrder(orderId);
        if (existing is null)
        {
            return ManualTradingResult.Reject("ORDER_NOT_FOUND", "Order was not found.");
        }

        if (existing.AccountId is { } owner && owner != accountId)
        {
            return ManualTradingResult.Reject("ACCOUNT_MISMATCH", "Order does not belong to the requested account.");
        }

        modification = OrderModificationValidator.Normalize(existing, modification);
        if (!OrderModificationValidator.TryValidate(existing, modification, out var code, out var reason))
        {
            return ManualTradingResult.Reject(code, reason);
        }

        kernel.Post(new ModifyOrderCommand
        {
            OrderId = orderId,
            Modification = modification,
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = kernel.Clock.UtcNowNs,
        });
        await kernel.FlushAsync(cancellationToken).ConfigureAwait(false);
        var updated = kernel.Execution.GetOrder(orderId);
        if (updated is null)
        {
            return ManualTradingResult.Reject("ORDER_NOT_FOUND", "Order disappeared after modify.");
        }

        return updated.Status switch
        {
            OrderStatus.PendingUpdate => ManualTradingResult.Accept(orderId.Value),
            OrderStatus.Accepted or OrderStatus.PartiallyFilled =>
                ManualTradingResult.Accept(orderId.Value),
            OrderStatus.UpdateRejected =>
                ManualTradingResult.Reject("MODIFY_REJECTED", updated.RejectReason ?? updated.Status.ToString()),
            OrderStatus.Denied or OrderStatus.Rejected =>
                ManualTradingResult.Reject("MODIFY_REJECTED", updated.RejectReason ?? updated.Status.ToString()),
            _ => ManualTradingResult.Accept(orderId.Value),
        };
    }

    public async Task<BrokerTradingSyncResult> SyncBrokerTradingStateAsync(
        AccountId accountId,
        CancellationToken cancellationToken)
    {
        var kernel = TryGetActiveKernel();
        if (kernel is null)
        {
            return new BrokerTradingSyncResult(false, "No runtime is active.");
        }

        try
        {
            if (_routingExecution is not null)
            {
                await _routingExecution.QueryOpenOrdersAsync(cancellationToken).ConfigureAwait(false);
                await _routingExecution.QueryPositionsAsync(cancellationToken).ConfigureAwait(false);
            }

            if (_fillHistoryQuery is not null)
            {
                var fills = await _fillHistoryQuery.QueryRecentFillsAsync(accountId, cancellationToken)
                    .ConfigureAwait(false);
                foreach (var fill in fills)
                {
                    kernel.Post(new BrokerFillReceivedIngress(fill, fill.FillId.Value));
                }
            }

            if (kernel is TradingKernel tradingKernel && _positionQuery is not null)
            {
                var lines = await _positionQuery.QueryPositionsAsync(accountId, cancellationToken)
                    .ConfigureAwait(false);
                tradingKernel.ImportBrokerPositionsIfFlat(lines);
                tradingKernel.ApplyBrokerPositionMarks(lines);
            }

            await kernel.FlushAsync(cancellationToken).ConfigureAwait(false);
            return new BrokerTradingSyncResult(true);
        }
        catch (Exception ex)
        {
            return new BrokerTradingSyncResult(false, ex.Message);
        }
    }

    public IReadOnlyList<Fill> GetRecordedFills(AccountId accountId) =>
        TryGetActiveKernel() is TradingKernel kernel
            ? kernel.TradingCache.GetFills(accountId)
            : [];

    private static ManualTradingResult ResolveManualOrderResult(ITradingKernel kernel, OrderRequest request)
    {
        Order? match = kernel.Execution.GetOpenOrders()
            .FirstOrDefault(o => o.ClientOrderId == request.ClientOrderId);
        if (match is null && kernel.Execution is ExecutionEngine engine && request.AccountId is { } accountId)
        {
            match = engine.GetAllOrders(accountId)
                .FirstOrDefault(o => o.ClientOrderId == request.ClientOrderId);
        }

        match ??= kernel.Execution.GetOrder(new OrderId(request.ClientOrderId.Value));
        if (match is null)
        {
            return ManualTradingResult.Reject("ORDER_NOT_FOUND", "Order was not accepted into the trading core.");
        }

        return match.Status switch
        {
            OrderStatus.Denied or OrderStatus.Rejected =>
                ManualTradingResult.Reject(
                    "ORDER_REJECTED",
                    match.RejectReason ?? match.Status.ToString()),
            _ => ManualTradingResult.Accept(match.OrderId.Value),
        };
    }

    private async Task<ManualTradingResult> TryCancelBrokerOnlyOrderAsync(
        OrderId orderId,
        AccountId accountId,
        CancellationToken cancellationToken)
    {
        if (_brokerRegistry is null || _brokerAccountCatalog is null
            || !_brokerAccountCatalog.TryResolve(accountId, out var binding)
            || !_brokerRegistry.TryGetExecution(binding.ExecutionClientId, out var execution))
        {
            return ManualTradingResult.Reject("ORDER_NOT_FOUND", "Order was not found in the session book.");
        }

        await execution.CancelOrderAsync(orderId, cancellationToken).ConfigureAwait(false);
        return ManualTradingResult.Accept(orderId.Value);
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
            new Strategies.NoOpLiveStrategy(DispatchOrderEvent),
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