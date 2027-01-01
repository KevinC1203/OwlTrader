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
    private readonly record struct VenueOrderKey(
        FubonBrokerOrderChannel Channel,
        AccountId AccountId,
        string VenueOrderId);

    private readonly object _gate = new();
    private readonly Dictionary<OrderId, FubonBrokerOrderHandle> _byOrderId = new();
    private readonly Dictionary<ClientOrderId, OrderId> _byClientOrderId = new();
    private readonly Dictionary<OrderId, ClientOrderId> _clientOrderIdByOrderId = new();
    private readonly Dictionary<VenueOrderKey, OrderId> _byVenueOrderId = new();
    private readonly Dictionary<OrderId, InstrumentId> _instrumentByOrderId = new();
    private readonly Dictionary<ClientOrderId, AccountId> _accountByClientOrderId = new();
    private readonly Dictionary<OrderId, AccountId> _accountByOrderId = new();

    public void RememberFutOpt(OrderId orderId, ClientOrderId clientOrderId, AccountId accountId, FutOptOrderResult result) =>
        Remember(orderId, clientOrderId, accountId, new FubonBrokerOrderHandle
        {
            Channel = FubonBrokerOrderChannel.FutOpt,
            FutOpt = result,
        });

    public void RememberStock(OrderId orderId, ClientOrderId clientOrderId, AccountId accountId, OrderResult result) =>
        Remember(orderId, clientOrderId, accountId, new FubonBrokerOrderHandle
        {
            Channel = FubonBrokerOrderChannel.Stock,
            Stock = result,
        });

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
        ArgumentNullException.ThrowIfNull(handle);
        var venueOrderId = handle.Channel == FubonBrokerOrderChannel.Stock
            ? handle.Stock?.orderNo
            : handle.FutOpt?.orderNo;

        lock (_gate)
        {
            _byOrderId[orderId] = handle;
            _byClientOrderId[clientOrderId] = orderId;
            _clientOrderIdByOrderId[orderId] = clientOrderId;
            _accountByClientOrderId[clientOrderId] = accountId;
            _accountByOrderId[orderId] = accountId;
            if (!string.IsNullOrWhiteSpace(venueOrderId))
            {
                _byVenueOrderId[new VenueOrderKey(handle.Channel, accountId, venueOrderId.Trim())] = orderId;
            }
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

    public OrderId? ResolveOrderIdByVenueOrderId(
        FubonBrokerOrderChannel channel,
        AccountId? accountId,
        string? venueOrderId)
    {
        if (string.IsNullOrWhiteSpace(venueOrderId))
        {
            return null;
        }

        var normalized = venueOrderId.Trim();
        lock (_gate)
        {
            if (accountId.HasValue)
            {
                return _byVenueOrderId.TryGetValue(
                    new VenueOrderKey(channel, accountId.Value, normalized),
                    out var exact)
                    ? exact
                    : null;
            }

            OrderId? match = null;
            foreach (var (key, id) in _byVenueOrderId)
            {
                if (key.Channel == channel && string.Equals(key.VenueOrderId, normalized, StringComparison.Ordinal))
                {
                    if (match.HasValue && match.Value != id)
                    {
                        return null;
                    }

                    match = id;
                }
            }

            return match;
        }
    }

    public OrderId? ResolveOrderId(
        string? userDef,
        string? venueOrderId,
        FubonBrokerOrderChannel channel,
        AccountId? accountId = null)
    {
        if (!string.IsNullOrWhiteSpace(userDef))
        {
            var byClient = ResolveOrderId(new ClientOrderId(userDef.Trim()));
            if (byClient is not null)
            {
                return byClient;
            }
        }

        return ResolveOrderIdByVenueOrderId(channel, accountId, venueOrderId);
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