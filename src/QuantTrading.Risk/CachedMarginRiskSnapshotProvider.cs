namespace QuantTrading.Risk;

using QuantTrading.Domain;

/// <summary>Thread-safe margin cache with TTL (REQ-004 §2.9).</summary>
public sealed class CachedMarginRiskSnapshotProvider : IMarginRiskSnapshotProvider
{
    private readonly object _gate = new();
    private readonly TimeSpan _ttl;
    private MarginRiskSnapshot? _snapshot;
    private DateTime _expiresUtc;

    public CachedMarginRiskSnapshotProvider(TimeSpan ttl) => _ttl = ttl;

    public void Update(AccountId accountId, MarginRiskSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _ = accountId;
        lock (_gate)
        {
            _snapshot = snapshot;
            _expiresUtc = DateTime.UtcNow + _ttl;
        }
    }

    public MarginRiskSnapshot? TryGetSnapshot(AccountId accountId)
    {
        _ = accountId;
        lock (_gate)
        {
            if (_snapshot is null || DateTime.UtcNow > _expiresUtc)
            {
                return null;
            }

            return _snapshot;
        }
    }
}