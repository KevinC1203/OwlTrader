namespace QuantTrading.Core.EventLoop;

public sealed class CoreEventLoopOptions
{
    /// <summary>Bounded ingress capacity. Overflow faults the loop (no silent drop).</summary>
    public int IngressCapacity { get; init; } = 10_000;

    public bool FaultOnHandlerException { get; init; }
}