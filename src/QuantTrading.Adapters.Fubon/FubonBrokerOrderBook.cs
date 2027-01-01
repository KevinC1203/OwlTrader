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
    private readonly Dictionary<OrderId, ClientOrderId> _clientOrderIdByOrderId = new();
    private readonly Dictionary<string, OrderId> _byVenueOrderId = new(StringComparer.Ordinal);
    private readonly Dictionary<OrderId, InstrumentId> _instrumentByOrderId = new();
    private readonly Dictionary<ClientOrderId, AccountId> _accountByClientOrderId = new();
    private readonly Dictionary<OrderId, AccountId> _accountByOrderId = new();

    public void RememberFutOpt(OrderId orderId, ClientOrderId clientOrderId, AccountId accountId, FutOptOrderResult result)
    {
        Remember(orderId, clientOrderId, accountId, new FubonBrokerOrderHandle
        {
            Channel = FubonBrokerOrderChannel.FutOpt,
            FutOpt = result,
        });

        if (!string.IsNullOrWhiteSpace(result?.orderNo))
        {
            lock (_gate)
            {
                _byVenueOrderId[result.orderNo.Trim()] = orderId;
            }
        }
    }

    public void RememberStock(OrderId orderId, ClientOrderId clientOrderId, AccountId accountId, OrderResult result)
    {
        Remember(orderId, clientOrderId, accountId, new FubonBrokerOrderHandle
        {
            Channel = FubonBrokerOrderChannel.Stock,
            Stock = result,
        });

        if (!string.IsNullOrWhiteSpace(result?.orderNo))
        {
            lock (_gate)
            {
                _byVenueOrderId[result.orderNo.Trim()] = orderId;
            }
        }
    }

    public void RememberPendingOrder(OrderId orderId, ClientOrderId clientOrderId) =>
        RememberPendingOrder(orderId, clientOrderId, instrumentId: null);

    public void RememberPendingOrder(OrderId orderId, ClientOrderId clientOrderId, InstrumentId? instrumentId)
    {
        lock (_gate)
        {
            _byClientOrderId[clientOrderId] = orderId;
            _clientOrderIdByOrderId[orderId] = clientOrderId;
            if (instrumentId.HasValue)
            {
                _instrumentByOrderId[orderId] = instrumentId.Value;
            }
        }
    }

    public void Remember(OrderId orderId, ClientOrderId clientOrderId, AccountId accountId, FubonBrokerOrderHandle handle)
    {
        lock (_gate)
        {
            _byOrderId[orderId] = handle;
            _byClientOrderId[clientOrderId] = orderId;
            _clientOrderIdByOrderId[orderId] = clientOrderId;
            _accountByClientOrderId[clientOrderId] = accountId;
            _accountByOrderId[orderId] = accountId;
        }
    }

    public AccountId? ResolveAccountId(OrderId orderId)
    {
        lock (_gate)
        {
            return _accountByOrderId.TryGetValue(orderId, out var id) ? id : null;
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

    public OrderId? ResolveOrderIdByVenueOrderId(string? venueOrderId)
    {
        if (string.IsNullOrWhiteSpace(venueOrderId))
        {
            return null;
        }

        lock (_gate)
        {
            return _byVenueOrderId.TryGetValue(venueOrderId.Trim(), out var id) ? id : null;
        }
    }

    public OrderId? ResolveOrderId(string? userDef, string? venueOrderId)
    {
        if (!string.IsNullOrWhiteSpace(userDef))
        {
            var byClient = ResolveOrderId(new ClientOrderId(userDef.Trim()));
            if (byClient is not null)
            {
                return byClient;
            }
        }

        return ResolveOrderIdByVenueOrderId(venueOrderId);
    }

    public InstrumentId? ResolveInstrumentId(OrderId orderId)
    {
        lock (_gate)
        {
            return _instrumentByOrderId.TryGetValue(orderId, out var instrument) ? instrument : null;
        }
    }

    public ClientOrderId? ResolveClientOrderId(OrderId orderId)
    {
        lock (_gate)
        {
            return _clientOrderIdByOrderId.TryGetValue(orderId, out var clientId) ? clientId : null;
        }
    }

    public AccountId? ResolveAccountId(ClientOrderId clientOrderId)
    {
        lock (_gate)
        {
            return _accountByClientOrderId.TryGetValue(clientOrderId, out var id) ? id : null;
        }
    }
}