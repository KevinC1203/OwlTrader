namespace QuantTrading.Core;

using QuantTrading.Core.EventLoop;

/// <summary>Read-only view of Trading Core dispatch context for handlers running on the core thread.</summary>
public static class CoreExecutionContext
{
    public static bool IsCoreThread => CoreThreadContext.IsCoreThread;

    public static long CurrentSequence => CoreThreadContext.IsCoreThread ? CoreThreadContext.CurrentSequence : 0;
}