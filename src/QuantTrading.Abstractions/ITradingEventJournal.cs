namespace QuantTrading.Abstractions;

/// <summary>Append-only trading event journal (ADR-006).</summary>
public interface ITradingEventJournal
{
    Task AppendAsync(TradingJournalRecord record, CancellationToken cancellationToken);

    Task<IReadOnlyList<TradingJournalRecord>> ReadAllAsync(CancellationToken cancellationToken);
}

public sealed record TradingJournalRecord(
    long Sequence,
    long RecordedAtNs,
    string EventType,
    string PayloadJson,
    int SchemaVersion);