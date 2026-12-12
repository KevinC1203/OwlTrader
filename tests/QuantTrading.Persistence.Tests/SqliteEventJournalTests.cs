using QuantTrading.Abstractions;
using QuantTrading.Domain;
using QuantTrading.Persistence;

namespace QuantTrading.Persistence.Tests;

public sealed class SqliteEventJournalTests
{
    [Fact]
    public async Task ADR006_ReplayOrderIntentsIsDeterministic()
    {
        var path = Path.Combine(Path.GetTempPath(), $"owl-journal-{Guid.NewGuid():N}.db");
        await using var journal = await SqliteEventJournal.OpenAsync(path);

        var entry = new OrderIntentJournalEntry
        {
            SequenceNumber = journal.AllocateSequenceNumber(),
            ClientOrderId = new ClientOrderId("c1"),
            InstrumentId = new InstrumentId("TX202612"),
            Side = OrderSide.Buy,
            Quantity = 1,
            RecordedAtUtcNs = 1_000_000L,
        };

        Assert.True(await journal.TryAppendOrderIntentAsync(entry, CancellationToken.None));

        var replayed = new List<OrderIntentJournalEntry>();
        await foreach (var row in journal.ReadOrderIntentsAsync(CancellationToken.None))
        {
            replayed.Add(row);
        }

        Assert.Single(replayed);
        Assert.Equal("c1", replayed[0].ClientOrderId.Value);
    }

    [Fact]
    public async Task ADR006_DuplicateSequenceAppendFails()
    {
        var path = Path.Combine(Path.GetTempPath(), $"owl-journal-{Guid.NewGuid():N}.db");
        await using var journal = await SqliteEventJournal.OpenAsync(path);

        var entry = new OrderIntentJournalEntry
        {
            SequenceNumber = 1,
            ClientOrderId = new ClientOrderId("c1"),
            InstrumentId = new InstrumentId("TX202612"),
            Side = OrderSide.Buy,
            Quantity = 1,
            RecordedAtUtcNs = 1,
        };

        Assert.True(await journal.TryAppendOrderIntentAsync(entry, CancellationToken.None));
        Assert.False(await journal.TryAppendOrderIntentAsync(entry with { ClientOrderId = new ClientOrderId("c2") }, CancellationToken.None));
    }
}