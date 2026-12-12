namespace QuantTrading.Persistence.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Persistence;

public sealed class SqliteTradingEventJournalTests
{
    [Fact]
    public async Task ADR006_append_only_journal_preserves_insertion_order()
    {
        var path = Path.Combine(Path.GetTempPath(), $"qt-journal-{Guid.NewGuid():N}.db");
        await using var journal = new SqliteTradingEventJournal(path);
        await journal.AppendAsync(
            new TradingJournalRecord(0, 1, "OrderIntent", """{"clientOrderId":"a1"}""", SqliteTradingEventJournal.SchemaVersion),
            CancellationToken.None).ConfigureAwait(true);
        await journal.AppendAsync(
            new TradingJournalRecord(0, 2, "OrderIntent", """{"clientOrderId":"a2"}""", SqliteTradingEventJournal.SchemaVersion),
            CancellationToken.None).ConfigureAwait(true);

        var rows = await journal.ReadAllAsync(CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(2, rows.Count);
        Assert.Equal(1, rows[0].Sequence);
        Assert.Equal(2, rows[1].Sequence);
        Assert.Contains("a1", rows[0].PayloadJson, StringComparison.Ordinal);
    }
}