namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Domain;

/// <summary>Backward-compatible name; stores futopt and stock broker handles.</summary>
public sealed class FubonNeoOrderResultBook : FubonBrokerOrderBook
{
    public void Remember(OrderId orderId, ClientOrderId clientOrderId, AccountId accountId, FutOptOrderResult result) =>
        RememberFutOpt(orderId, clientOrderId, accountId, result);

    public bool TryGetFutOpt(OrderId orderId, out FutOptOrderResult? result)
    {
        if (TryGet(orderId, out var handle) && handle?.FutOpt is { } futOpt)
        {
            result = futOpt;
            return true;
        }

        result = null;
        return false;
    }

    public void RememberBrokerOnly(AccountId accountId, ClientOrderId? clientOrderId, FutOptOrderResult result)
    {
        var syntheticId = new OrderId($"broker:{result.orderNo}");
        Remember(
            syntheticId,
            clientOrderId ?? new ClientOrderId(result.orderNo ?? syntheticId.Value),
            accountId,
            result);
    }
}