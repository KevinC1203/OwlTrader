namespace QuantTrading.Live;

using QuantTrading.Abstractions;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Domain;
using QuantTrading.Risk;

/// <summary>Composes Fubon Neo SDK with <see cref="LiveRuntime"/> (REQ-011).</summary>
public static class FubonNeoLiveBootstrap
{
    public sealed record Components(
        LiveRuntime Runtime,
        FubonNeoSession Session,
        FubonNeoExecutionClient ExecutionClient,
        FubonNeoMarketDataClient MarketDataClient,
        FubonNeoBrokerQueries BrokerQueries,
        CachedMarginRiskSnapshotProvider MarginCache);

    public static Components Create(
        LiveRuntimeConfig liveConfig,
        FubonNeoConnectionOptions connectionOptions,
        IStrategy strategy,
        AccountId accountId,
        Action<IExecutionIngressEvent> postExecutionIngress,
        Action<MarketDataEvent> postMarketDataIngress,
        Func<OrderId, OrderStatus?>? tryGetOrderStatus = null,
        IInstrumentSpecificationSource? specifications = null,
        Func<TradingSessionKind>? sessionKind = null)
    {
        ArgumentNullException.ThrowIfNull(liveConfig);
        ArgumentNullException.ThrowIfNull(connectionOptions);
        ArgumentNullException.ThrowIfNull(strategy);
        ArgumentNullException.ThrowIfNull(postExecutionIngress);
        ArgumentNullException.ThrowIfNull(postMarketDataIngress);

        var session = new FubonNeoSession(connectionOptions);
        var book = new FubonNeoOrderResultBook();
        var publisher = new FubonIngressPublisher(postExecutionIngress);
        var router = new FubonNeoIngressRouter(
            publisher,
            book,
            tryGetOrderStatus ?? (_ => null),
            accountId,
            () => new UtcNanoseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L),
            postExecutionIngress,
            specifications);

        var execution = new FubonNeoExecutionClient(
            session,
            book,
            publisher,
            router,
            postExecutionIngress,
            specifications,
            sessionKind);

        var queries = new FubonNeoBrokerQueries(session, specifications);
        var marginCache = new CachedMarginRiskSnapshotProvider(TimeSpan.FromSeconds(30));
        var marketData = new FubonNeoMarketDataClient(session, postMarketDataIngress, specifications: specifications);

        var runtime = LiveRuntime.CreateFromConfig(
            liveConfig,
            execution,
            strategy,
            brokerOrderQuery: queries,
            brokerPositionQuery: queries);

        return new Components(runtime, session, execution, marketData, queries, marginCache);
    }
}