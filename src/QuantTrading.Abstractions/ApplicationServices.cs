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

    Task StopAsync(CancellationToken cancellationToken);

    Task SubmitManualOrderAsync(OrderRequest request, CancellationToken cancellationToken);

    Task CancelManualOrderAsync(OrderId orderId, CancellationToken cancellationToken);

    IReadOnlyList<TradingAccountBinding> GetTradingAccounts();

    IReadOnlyList<Position> GetPositions(AccountId accountId);

    AccountSnapshot? GetAccountSnapshot(AccountId accountId);

    IReadOnlyList<Order> GetOpenOrders(AccountId accountId);

    IReadOnlyList<Order> GetOrdersWithFills(AccountId accountId);
}