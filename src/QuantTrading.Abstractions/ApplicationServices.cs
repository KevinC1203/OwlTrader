using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

public interface IBacktestApplicationService
{
    Task<BacktestResult> RunAsync(
        BacktestRequest request,
        IProgress<BacktestProgress>? progress,
        CancellationToken cancellationToken);
}

public interface ITradingApplicationService
{
    Task StartSimulationAsync(CancellationToken cancellationToken);

    Task StartLiveAsync(CancellationToken cancellationToken);

    Task StartMultiBrokerDemoAsync(CancellationToken cancellationToken);

    Task StartMultiBrokerAsync(MultiBrokerApplicationPaths paths, CancellationToken cancellationToken);

    Task StartFubonNeoLiveAsync(CancellationToken cancellationToken);

    Task<bool> ReconcileBrokerPositionsAsync(AccountId accountId, CancellationToken cancellationToken);

    Task<BrokerMarginSnapshot?> GetBrokerMarginSnapshotAsync(
        AccountId accountId,
        CancellationToken cancellationToken);

    Task SubscribeMarketDataAsync(
        AccountId accountId,
        InstrumentId instrumentId,
        MarketDataType dataType,
        CancellationToken cancellationToken);

    Task UnsubscribeMarketDataAsync(
        AccountId accountId,
        InstrumentId instrumentId,
        MarketDataType dataType,
        CancellationToken cancellationToken);

    IDisposable AddOrderEventListener(Action<OrderEvent> listener);

    MarketDataPoolHealthSnapshot? TryGetMarketDataPoolHealth();

    Task StopAsync(CancellationToken cancellationToken);

    Task<ManualTradingResult> SubmitManualOrderAsync(OrderRequest request, CancellationToken cancellationToken);

    Task<ManualTradingResult> CancelManualOrderAsync(
        OrderId orderId,
        AccountId accountId,
        CancellationToken cancellationToken);

    Task<ManualTradingResult> ModifyManualOrderAsync(
        OrderId orderId,
        AccountId accountId,
        OrderModification modification,
        CancellationToken cancellationToken);

    Task<BrokerTradingSyncResult> SyncBrokerTradingStateAsync(
        AccountId accountId,
        CancellationToken cancellationToken);

    IReadOnlyList<Fill> GetRecordedFills(AccountId accountId);

    IReadOnlyList<TradingAccountBinding> GetTradingAccounts();

    IReadOnlyList<Position> GetPositions(AccountId accountId);

    AccountSnapshot? GetAccountSnapshot(AccountId accountId);

    IReadOnlyList<Order> GetOpenOrders(AccountId accountId);

    IReadOnlyList<Order> GetOrdersWithFills(AccountId accountId);

    bool IsRuntimeActive { get; }

    /// <summary>True when multi-broker live runtime (market-data routing and manual orders) is active — not simulation-only.</summary>
    bool IsMultiBrokerLiveRuntimeActive { get; }

    ITradingKernel? TryGetActiveKernel();

    Task<IReadOnlyList<BrokerWorkingOrderSnapshot>> QueryBrokerWorkingOrdersAsync(
        AccountId accountId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<Fill>> QueryBrokerRecentFillsAsync(
        AccountId accountId,
        CancellationToken cancellationToken);
}