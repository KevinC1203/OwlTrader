namespace QuantTrading.Risk;

public sealed class KillSwitchState
{
    public bool IsTripped { get; private set; }

    public string? Reason { get; private set; }

    public DateTimeOffset? TrippedAtUtc { get; private set; }

    public void Trip(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        IsTripped = true;
        Reason = reason;
        TrippedAtUtc = DateTimeOffset.UtcNow;
    }

    public void Reset()
    {
        IsTripped = false;
        Reason = null;
        TrippedAtUtc = null;
    }
}