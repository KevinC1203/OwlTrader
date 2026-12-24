namespace QuantTrading.Application;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

internal sealed class KernelIngressHolder
{
    private readonly object _listenerGate = new();
    private readonly List<Action<MarketDataEvent>> _marketListeners = [];

    public ITradingKernel? Kernel { get; set; }

    public void PostExecution(IExecutionIngressEvent ingress) =>
        Kernel?.Post(ingress);

    public void PostMarket(MarketDataEvent marketEvent)
    {
        Kernel?.Post(marketEvent);
        Action<MarketDataEvent>[] snapshot;
        lock (_listenerGate)
        {
            snapshot = _marketListeners.ToArray();
        }

        foreach (var listener in snapshot)
        {
            listener(marketEvent);
        }
    }

    public IDisposable AddMarketDataListener(Action<MarketDataEvent> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        lock (_listenerGate)
        {
            _marketListeners.Add(listener);
        }

        return new ListenerRegistration(() =>
        {
            lock (_listenerGate)
            {
                _marketListeners.Remove(listener);
            }
        });
    }

    private sealed class ListenerRegistration(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }
}