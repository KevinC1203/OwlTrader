namespace QuantTrading.Execution;

using QuantTrading.Domain;

public interface IBrokerFillHistoryQuery
{
    Task<IReadOnlyList<Fill>> QueryRecentFillsAsync(
        AccountId accountId,
        CancellationToken cancellationToken);
}