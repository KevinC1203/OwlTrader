namespace QuantTrading.Abstractions;

using QuantTrading.Domain;

/// <summary>Append-only event journal (ADR-006).</summary>
public interface IEventJournal
{
    int SchemaVersion { get; }

    /// <summary>Append before external side effects. Returns false if the write failed.</summary>
    ValueTask<bool> TryAppendOrderIntentAsync(OrderIntentJournalEntry entry, CancellationToken cancellationToken);

    IAsyncEnumerable<OrderIntentJournalEntry> ReadOrderIntentsAsync(CancellationToken cancellationToken);
}

public sealed record OrderIntentJournalEntry
{
    public required long SequenceNumber { get; init; }

    public required ClientOrderId ClientOrderId { get; init; }

    public required InstrumentId InstrumentId { get; init; }

    public required OrderSide Side { get; init; }

    public required int Quantity { get; init; }

    public required long RecordedAtUtcNs { get; init; }
}