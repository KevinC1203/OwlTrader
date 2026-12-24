namespace QuantTrading.Adapters.Fubon;

using QuantTrading.Domain;

/// <summary>Multiplexes trade ticks to every active <see cref="IFubonQuoteGateway.SubscribeTradesAsync"/> handler.</summary>
public sealed class FubonTradeSubscriberHub
{
    private readonly List<Action<TradeTick>> _handlers = [];
    private readonly object _gate = new();

    public int HandlerCount
    {
        get
        {
            lock (_gate)
            {
                return _handlers.Count;
            }
        }
    }

    public void Subscribe(Action<TradeTick> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_gate)
        {
            _handlers.Add(handler);
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _handlers.Clear();
        }
    }

    public void Publish(TradeTick trade)
    {
        ArgumentNullException.ThrowIfNull(trade);
        Action<TradeTick>[] snapshot;
        lock (_gate)
        {
            snapshot = _handlers.ToArray();
        }

        foreach (var handler in snapshot)
        {
            handler(trade);
        }
    }
}