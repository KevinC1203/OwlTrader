namespace QuantTrading.Execution;

public sealed class FillDeduplicator
{
    private readonly HashSet<string> _keys = new(StringComparer.Ordinal);

    public bool TryRegister(string deduplicationKey)
    {
        if (string.IsNullOrWhiteSpace(deduplicationKey))
        {
            throw new ArgumentException("Deduplication key is required.", nameof(deduplicationKey));
        }

        return _keys.Add(deduplicationKey);
    }
}