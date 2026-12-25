namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Domain;

public enum FubonBrokerOrderChannel
{
    FutOpt = 0,
    Stock = 1,
}

public sealed class FubonBrokerOrderHandle
{
    public required FubonBrokerOrderChannel Channel { get; init; }

    public FutOptOrderResult? FutOpt { get; init; }

    public OrderResult? Stock { get; init; }
}

/// <summary>Maps core <see cref="OrderId"/> to broker order handles for cancel/modify/query.</summary>
public class FubonBrokerOrderBook
{
    private readonly object _gate = new();
    private readonly Dictionary<OrderId, FubonBrokerOrderHandle> _byOrderId = new();
    private readonly Dictionary<ClientOrderId, OrderId> _byClientOrderId = new();

    public void RememberFutOpt(OrderId orderId, ClientOrderId clientOrderId, FutOptOrderResult result) =>
        Remember(orderId, clientOrderId, new FubonBrokerOrderHandle
        {
            Channel = FubonBrokerOrderChannel.FutOpt,
            FutOpt = result,
        });

    public void RememberStock(OrderId orderId, ClientOrderId clientOrderId, OrderResult result) =>
        Remember(orderId, clientOrderId, new FubonBrokerOrderHandle
        {
            Channel = FubonBrokerOrderChannel.Stock,
            Stock = result,
        });

    public void Remember(OrderId orderId, ClientOrderId clientOrderId, FubonBrokerOrderHandle handle)
    {
        lock (_gate)
        {
            _byOrderId[orderId] = handle;
            _byClientOrderId[clientOrderId] = orderId;
        }
    }

    public bool TryGet(OrderId orderId, out FubonBrokerOrderHandle? handle)
    {
        lock (_gate)
        {
            if (_byOrderId.TryGetValue(orderId, out var stored))
            {
                handle = stored;
                return true;
            }
        }

        handle = null;
        return false;
    }

    public OrderId? ResolveOrderId(ClientOrderId clientOrderId)
    {
        lock (_gate)
        {
            return _byClientOrderId.TryGetValue(clientOrderId, out var id) ? id : null;
        }
    }
}