namespace QuantTrading.Persistence;

using Microsoft.Data.Sqlite;
using QuantTrading.Abstractions;

/// <summary>SQLite append-only journal (ADR-006). Schema version 1 is fixed for MVP.</summary>
public sealed class SqliteTradingEventJournal : ITradingEventJournal, IAsyncDisposable
{
    public const int SchemaVersion = 1;

    private readonly SqliteConnection _connection;

    public SqliteTradingEventJournal(string databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            throw new ArgumentException("Database path is required.", nameof(databasePath));
        }

        _connection = new SqliteConnection($"Data Source={databasePath}");
        _connection.Open();
        InitializeSchema();
    }

    public async Task AppendAsync(TradingJournalRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        await using var command = _connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO trading_events (recorded_at_ns, event_type, payload_json, schema_version)
            VALUES ($recordedAtNs, $eventType, $payloadJson, $schemaVersion);
            """;
        command.Parameters.AddWithValue("$recordedAtNs", record.RecordedAtNs);
        command.Parameters.AddWithValue("$eventType", record.EventType);
        command.Parameters.AddWithValue("$payloadJson", record.PayloadJson);
        command.Parameters.AddWithValue("$schemaVersion", record.SchemaVersion);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TradingJournalRecord>> ReadAllAsync(CancellationToken cancellationToken)
    {
        var results = new List<TradingJournalRecord>();
        await using var command = _connection.CreateCommand();
        command.CommandText =
            """
            SELECT sequence, recorded_at_ns, event_type, payload_json, schema_version
            FROM trading_events
            ORDER BY sequence;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new TradingJournalRecord(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt32(4)));
        }

        return results;
    }

    public ValueTask DisposeAsync()
    {
        _connection.Dispose();
        return ValueTask.CompletedTask;
    }

    private void InitializeSchema()
    {
        using var command = _connection.CreateCommand();
        command.CommandText =
            """
            CREATE TABLE IF NOT EXISTS trading_events (
              sequence INTEGER PRIMARY KEY AUTOINCREMENT,
              recorded_at_ns INTEGER NOT NULL,
              event_type TEXT NOT NULL,
              payload_json TEXT NOT NULL,
              schema_version INTEGER NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }
}