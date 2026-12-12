namespace QuantTrading.Core.EventLoop;

internal static class CoreThreadContext
{
    [ThreadStatic]
    private static bool s_isCoreThread;

    [ThreadStatic]
    private static int s_dispatchDepth;

    [ThreadStatic]
    private static bool s_isDispatching;

    [ThreadStatic]
    private static long s_currentSequence;

    public static bool IsCoreThread => s_isCoreThread;

    public static int DispatchDepth => s_dispatchDepth;

    public static bool IsDispatching => s_isDispatching;

    public static long CurrentSequence => s_currentSequence;

    public static IDisposable Enter(long sequenceNumber)
    {
        s_isCoreThread = true;
        s_currentSequence = sequenceNumber;
        s_dispatchDepth++;
        return new Scope();
    }

    public static DispatchScope BeginDispatch() => new();

    internal readonly struct DispatchScope : IDisposable
    {
        public DispatchScope() => s_isDispatching = true;

        public void Dispose() => s_isDispatching = false;
    }

    private sealed class Scope : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            s_dispatchDepth--;
            if (s_dispatchDepth == 0)
            {
                s_isCoreThread = false;
                s_currentSequence = 0;
            }
        }
    }
}