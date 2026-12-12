namespace QuantTrading.Adapters.Example;

using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.Portfolio;
using QuantTrading.Risk;

public sealed class ExampleBrokerQueries : IBrokerOrderQuery, IBrokerPositionQuery, IMarginRiskSnapshotProvider
{
    public Task<BrokerOrderSnapshot?> TryGetByClientOrderIdAsync(
        AccountId accountId,
        ClientOrderId clientOrderId,
        CancellationToken cancellationToken)
    {
        _ = accountId;
        return Task.FromResult<BrokerOrderSnapshot?>(new BrokerOrderSnapshot
        {
            ClientOrderId = clientOrderId,
            BrokerStatus = 50,
            BrokerFilledLot = 0,
        });
    }

    public Task<IReadOnlyList<BrokerPositionLine>> QueryPositionsAsync(
        AccountId accountId,
        CancellationToken cancellationToken)
    {
        _ = accountId;
        return Task.FromResult<IReadOnlyList<BrokerPositionLine>>(Array.Empty<BrokerPositionLine>());
    }

    public MarginRiskSnapshot? TryGetSnapshot(AccountId accountId) =>
        new(Equity: 1_000_000, EstimatedTotalMargin: 0);
}