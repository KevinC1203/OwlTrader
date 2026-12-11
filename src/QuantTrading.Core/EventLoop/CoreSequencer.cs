namespace QuantTrading.Core.EventLoop;

internal sealed class CoreSequencer
{
    private long _nextSequence;

    public long LastAssignedSequence { get; private set; }

    public long Next()
    {
        var assigned = Interlocked.Increment(ref _nextSequence);
        LastAssignedSequence = assigned;
        return assigned;
    }
}