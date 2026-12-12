namespace QuantTrading.Core.EventLoop;

public sealed class CoreIngressOverflowException : Exception
{
    public CoreIngressOverflowException(int capacity)
        : base($"Core ingress queue is full (capacity {capacity}).")
    {
        Capacity = capacity;
    }

    public int Capacity { get; }
}