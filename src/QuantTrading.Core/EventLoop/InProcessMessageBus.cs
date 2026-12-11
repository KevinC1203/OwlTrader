namespace QuantTrading.Core.EventLoop;

using System.Reflection;

internal sealed class InProcessMessageBus
{
    private readonly Dictionary<Type, List<Subscription>> _subscriptions = new();
    private readonly object _gate = new();
    public IDisposable Subscribe<T>(Action<T> handler)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(handler);

        var subscription = new Subscription(typeof(T), handler);
        lock (_gate)
        {
            if (!_subscriptions.TryGetValue(typeof(T), out var list))
            {
                list = [];
                _subscriptions[typeof(T)] = list;
            }

            list.Add(subscription);
        }

        return new UnsubscribeToken(this, subscription);
    }

    public void Publish<T>(T message)
        where T : notnull
    {
        EnsureCanDispatchSynchronously();
        Dispatch(message);
    }

    public void Send<T>(T command)
        where T : notnull
    {
        EnsureCanDispatchSynchronously();
        Dispatch(command);
    }

    public void PublishUntyped(object message)
    {
        ArgumentNullException.ThrowIfNull(message);
        EnsureCanDispatchSynchronously();
        var method = typeof(InProcessMessageBus).GetMethod(
            nameof(DispatchUntypedGeneric),
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        method.MakeGenericMethod(message.GetType()).Invoke(this, [message]);
    }

    private void EnsureCanDispatchSynchronously()
    {
        if (!CoreThreadContext.IsCoreThread)
        {
            throw new InvalidOperationException("Publish and Send are only allowed on the Trading Core thread.");
        }

        if (CoreThreadContext.IsDispatching)
        {
            throw new CoreReentrancyException();
        }
    }

    private void DispatchUntypedGeneric<T>(T message)
        where T : notnull => Dispatch(message);

    private void Dispatch<T>(T message)
        where T : notnull
    {
        List<Subscription> snapshot;
        lock (_gate)
        {
            if (!_subscriptions.TryGetValue(typeof(T), out var list) || list.Count == 0)
            {
                return;
            }

            snapshot = list.ToList();
        }

        using var dispatch = CoreThreadContext.BeginDispatch();
        foreach (var subscription in snapshot)
        {
            if (!subscription.IsActive)
            {
                continue;
            }

            subscription.Invoke(message);
        }
    }

    private void Remove(Subscription subscription)
    {
        lock (_gate)
        {
            if (!_subscriptions.TryGetValue(subscription.MessageType, out var list))
            {
                return;
            }

            subscription.Deactivate();
            list.Remove(subscription);
            if (list.Count == 0)
            {
                _subscriptions.Remove(subscription.MessageType);
            }
        }
    }

    private sealed class Subscription(Type messageType, Delegate handler)
    {
        public Type MessageType { get; } = messageType;

        public Delegate Handler { get; } = handler;

        public bool IsActive { get; private set; } = true;

        public void Deactivate() => IsActive = false;

        public void Invoke<T>(T message)
            where T : notnull
        {
            ((Action<T>)Handler).Invoke(message);
        }
    }

    private sealed class UnsubscribeToken(InProcessMessageBus bus, Subscription subscription) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1)
            {
                return;
            }

            bus.Remove(subscription);
        }
    }
}