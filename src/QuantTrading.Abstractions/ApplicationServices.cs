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

    Task StopAsync(CancellationToken cancellationToken);

    Task SubmitManualOrderAsync(OrderRequest request, CancellationToken cancellationToken);

    IReadOnlyList<TradingAccountBinding> GetTradingAccounts();

    IReadOnlyList<Position> GetPositions(AccountId accountId);

    AccountSnapshot? GetAccountSnapshot(AccountId accountId);

    IReadOnlyList<Order> GetOpenOrders(AccountId accountId);
}