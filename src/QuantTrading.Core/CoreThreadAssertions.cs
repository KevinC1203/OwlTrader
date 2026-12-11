namespace QuantTrading.Core;

using QuantTrading.Core.EventLoop;

public static class CoreThreadAssertions
{
    public static void RequireCoreThread()
    {
        if (!CoreThreadContext.IsCoreThread)
        {
            throw new InvalidOperationException("This operation must run on the Trading Core thread.");
        }
    }
}