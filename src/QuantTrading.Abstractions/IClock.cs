namespace QuantTrading.Abstractions;

public interface IClock
{
    long UtcNowNs { get; }

    DateTimeOffset UtcNow { get; }

    Guid Schedule(long timestampNs, Action callback);

    bool Cancel(Guid timerId);
}