namespace QuantTrading.Execution;

using QuantTrading.Domain;

public interface IBrokerWorkingOrderQuery
{
    Task<IReadOnlyList<BrokerWorkingOrderSnapshot>> QueryWorkingOrdersAsync(
        AccountId accountId,
        CancellationToken cancellationToken);
}