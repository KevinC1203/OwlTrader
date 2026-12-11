namespace QuantTrading.Core.EventLoop;

public sealed class CoreReentrancyException : InvalidOperationException
{
    public CoreReentrancyException()
        : base("Synchronous Publish/Send is not allowed while dispatching on the core thread. Use Post to defer work.")
    {
    }
}