namespace QuantTrading.Live;

using QuantTrading.Abstractions;
using QuantTrading.Abstractions.RuntimeLogging;
using QuantTrading.Adapters.Example;
using QuantTrading.Adapters.Fubon;
using QuantTrading.BrokerRouting;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.Risk;
using QuantTrading.TradingCalendar;

public sealed record MultiBrokerLivePaths
{
    public required string BrokersJsonPath { get; init; }

    public required string AccountsJsonPath { get; init; }

    public required LiveTradingConfigPaths TradingPaths { get; init; }

    public required string EventJournalDbPath { get; init; }
}

/// <summary>Registers multiple broker adapters and composes a single live runtime (ADR-007).</summary>
public static class MultiBrokerLiveBootstrap
{
    public sealed record Components(
        LiveRuntime Runtime,
        IAccountBindingCatalog Catalog,
        AccountMarketDataRouter MarketDataRouter,
        BrokerRuntimeRegistry Registry,
        IMarginRiskSnapshotProvider MarginProvider);

    public static Components Create(
        MultiBrokerLivePaths paths,
        IStrategy strategy,
        Action<IExecutionIngressEvent> postExecutionIngress,
        Action<MarketDataEvent> postMarketDataIngress,
        IReadOnlyDictionary<BrokerClientId, FubonNeoConnectionOptions>? fubonConnections = null,
        bool marginCheckEnabled = false,
        IRuntimeLogSink? runtimeLogs = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(strategy);
        ArgumentNullException.ThrowIfNull(postExecutionIngress);
        ArgumentNullException.ThrowIfNull(postMarketDataIngress);

        var loaded = BrokerConfigDocuments.LoadRequired(paths.BrokersJsonPath, paths.AccountsJsonPath);
        var specifications = TaifexInstrumentSpecificationSource.LoadFromFile(
            paths.TradingPaths.InstrumentsConfigPath);
        var catalog = new AccountBindingCatalog(loaded.Accounts, loaded.Brokers);
        var accountsDirectory = Path.GetDirectoryName(Path.GetFullPath(paths.AccountsJsonPath))
            ?? throw new InvalidOperationException("accounts.json path must include a directory.");
        var accountRiskLimits = AccountRiskLimitsCatalog.LoadRequired(
            paths.TradingPaths.RiskLimitsPath,
            loaded.Accounts,
            accountsDirectory);
        BrokerLiveStartupValidator.ValidateMarginQuerySupport(catalog, marginCheckEnabled);

        var registry = new BrokerRuntimeRegistry();
        var statusBridge = new LiveKernelOrderStatusBridge();
        var holidays = TaifexHolidayCalendar.LoadFromFile(paths.TradingPaths.HolidayCalendarPath);
        var calendar = new TaifexTradingCalendar(holidays);
        var defaultSchedule = ProductSessionSchedule.FromTaifexStrings(["08:45", "13:45"], ["15:00", "05:00"]);
        Func<TradingSessionKind> sessionKind = () =>
            calendar.GetSessionKind(
                new UtcNanoseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L),
                defaultSchedule);
        var registeredClients = new HashSet<BrokerClientId>();
        foreach (var broker in loaded.Brokers)
        {
            if (!registeredClients.Add(broker.ClientId))
            {
                continue;
            }

            RegisterBroker(
                registry,
                broker,
                loaded.Accounts,
                catalog,
                postExecutionIngress,
                postMarketDataIngress,
                fubonConnections,
                specifications,
                statusBridge.TryGetStatus,
                sessionKind,
                runtimeLogs);
        }

        var routingExecution = registry.CreateRoutingExecutionClient(catalog);
        var marginProvider = registry.CreateCompositeMarginProvider(catalog);
        var orderQuery = registry.CreateCompositeOrderQuery(catalog);
        var positionQuery = registry.CreateCompositePositionQuery(catalog);
        var marketRouter = registry.CreateAccountMarketDataRouter(catalog);

        var defaultAccount = loaded.Accounts[0].AccountId;
        var liveConfig = new LiveRuntimeConfig
        {
            ConfigPaths = paths.TradingPaths,
            EventJournalDbPath = paths.EventJournalDbPath,
            AccountId = defaultAccount,
            ReconciliationOptions = ExecutionReconciliationOptions.GovernanceDefault,
        };

        var runtime = LiveRuntime.CreateFromConfig(
            liveConfig,
            routingExecution,
            strategy,
            brokerOrderQuery: orderQuery,
            brokerPositionQuery: positionQuery,
            accountCatalog: catalog,
            requireAccountIdOnOrders: true,
            marginRiskSnapshotProvider: marginProvider,
            accountRiskLimitsProvider: accountRiskLimits,
            sessionKind: sessionKind);

        statusBridge.Bind(runtime.Kernel);

        return new Components(runtime, catalog, marketRouter, registry, marginProvider);
    }

    private static void RegisterBroker(
        BrokerRuntimeRegistry registry,
        BrokerCapabilityDeclaration broker,
        IReadOnlyList<TradingAccountBinding> accounts,
        IAccountBindingCatalog catalog,
        Action<IExecutionIngressEvent> postExecutionIngress,
        Action<MarketDataEvent> postMarketDataIngress,
        IReadOnlyDictionary<BrokerClientId, FubonNeoConnectionOptions>? fubonConnections,
        IInstrumentSpecificationSource specifications,
        Func<OrderId, OrderStatus?> tryGetCoreStatus,
        Func<TradingSessionKind> sessionKind,
        IRuntimeLogSink? runtimeLogs)
    {
        var clientId = broker.ClientId;
        if (string.Equals(broker.Adapter, "example", StringComparison.OrdinalIgnoreCase))
        {
            var queries = new ExampleBrokerQueries();
            var execution = new ExampleExecutionClient(postExecutionIngress);
            var data = new ExampleMarketDataClient(postMarketDataIngress);
            registry.Register(clientId, execution, data, queries, queries, queries);
            return;
        }

        if (fubonConnections is null || !fubonConnections.TryGetValue(clientId, out var connection))
        {
            throw new InvalidOperationException($"Fubon connection options required for broker client '{clientId}'.");
        }

        var fubonAccount = accounts.First(a => a.ExecutionClientId == clientId);
        var session = new FubonNeoSession(connection);
        var book = new FubonNeoOrderResultBook();
        var publisher = new FubonIngressPublisher(postExecutionIngress);
        var router = new FubonNeoIngressRouter(
            publisher,
            book,
            tryGetCoreStatus,
            fubonAccount.AccountId,
            () => new UtcNanoseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L),
            postExecutionIngress);

        var fubonExecution = new FubonNeoExecutionClient(
            session,
            book,
            publisher,
            router,
            catalog,
            clientId,
            postExecutionIngress,
            specifications,
            sessionKind);

        var fubonQueries = new FubonNeoBrokerQueries(session, catalog, specifications, runtimeLogs);
        var marketData = new FubonNeoMarketDataClient(session, postMarketDataIngress, specifications: specifications);
        registry.Register(clientId, fubonExecution, marketData, fubonQueries, fubonQueries, fubonQueries);
    }
}