namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Domain;

/// <summary>Maps core <see cref="OrderId"/> to broker <see cref="FutOptOrderResult"/> for cancel/query.</summary>
public sealed class FubonNeoOrderResultBook
{
    private readonly object _gate = new();
    private readonly Dictionary<OrderId, FutOptOrderResult> _byOrderId = new();
    private readonly Dictionary<ClientOrderId, OrderId> _byClientOrderId = new();

    public void Remember(OrderId orderId, ClientOrderId clientOrderId, FutOptOrderResult result)
    {
        lock (_gate)
        {
            _byOrderId[orderId] = result;
            _byClientOrderId[clientOrderId] = orderId;
        }
    }

    public bool TryGet(OrderId orderId, out FutOptOrderResult? result)
    {
        lock (_gate)
        {
            if (_byOrderId.TryGetValue(orderId, out var stored))
            {
                result = stored;
                return true;
            }
        }

        result = null;
        return false;
    }

    public OrderId? ResolveOrderId(ClientOrderId clientOrderId)
    {
        lock (_gate)
        {
            return _byClientOrderId.TryGetValue(clientOrderId, out var id) ? id : null;
        }
    }

    public void RememberBrokerOnly(ClientOrderId? clientOrderId, FutOptOrderResult result)
    {
        var syntheticId = new OrderId($"broker:{result.orderNo}");
        Remember(syntheticId, clientOrderId ?? new ClientOrderId(result.orderNo ?? syntheticId.Value), result);
    }
}