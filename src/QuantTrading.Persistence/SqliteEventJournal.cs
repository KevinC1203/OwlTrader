namespace QuantTrading.Persistence;

using Microsoft.Data.Sqlite;
using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class SqliteEventJournal : IEventJournal, IAsyncDisposable
{
    public const int CurrentSchemaVersion = 1;

    private readonly SqliteConnection _connection;
    private long _nextSequence = 1;

    private SqliteEventJournal(SqliteConnection connection)
    {
        _connection = connection;
    }

    public int SchemaVersion => CurrentSchemaVersion;

    public static async Task<SqliteEventJournal> OpenAsync(
        string databasePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var directory = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var connection = new SqliteConnection($"Data Source={databasePath}");
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var journal = new SqliteEventJournal(connection);
        await journal.InitializeSchemaAsync(cancellationToken).ConfigureAwait(false);
        return journal;
    }

    public async ValueTask<bool> TryAppendOrderIntentAsync(
        OrderIntentJournalEntry entry,
        CancellationToken cancellationToken)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText = """
            INSERT INTO order_intents (
                sequence_number, client_order_id, instrument_id, side, quantity, recorded_at_utc_ns)
            VALUES ($seq, $cid, $inst, $side, $qty, $ts);
            """;
        command.Parameters.AddWithValue("$seq", entry.SequenceNumber);
        command.Parameters.AddWithValue("$cid", entry.ClientOrderId.Value);
        command.Parameters.AddWithValue("$inst", entry.InstrumentId.Value);
        command.Parameters.AddWithValue("$side", (int)entry.Side);
        command.Parameters.AddWithValue("$qty", entry.Quantity);
        command.Parameters.AddWithValue("$ts", entry.RecordedAtUtcNs);

        try
        {
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _nextSequence = Math.Max(_nextSequence, entry.SequenceNumber + 1);
            return true;
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    public async IAsyncEnumerable<OrderIntentJournalEntry> ReadOrderIntentsAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText = """
            SELECT sequence_number, client_order_id, instrument_id, side, quantity, recorded_at_utc_ns
            FROM order_intents
            ORDER BY sequence_number ASC;
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return new OrderIntentJournalEntry
            {
                SequenceNumber = reader.GetInt64(0),
                ClientOrderId = new ClientOrderId(reader.GetString(1)),
                InstrumentId = new InstrumentId(reader.GetString(2)),
                Side = (OrderSide)reader.GetInt32(3),
                Quantity = reader.GetInt32(4),
                RecordedAtUtcNs = reader.GetInt64(5),
            };
        }
    }

    public long AllocateSequenceNumber() => _nextSequence++;

    public ValueTask DisposeAsync()
    {
        _connection.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task InitializeSchemaAsync(CancellationToken cancellationToken)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS schema_meta (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                version INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS order_intents (
                sequence_number INTEGER PRIMARY KEY,
                client_order_id TEXT NOT NULL,
                instrument_id TEXT NOT NULL,
                side INTEGER NOT NULL,
                quantity INTEGER NOT NULL,
                recorded_at_utc_ns INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_order_intents_client_order_id
                ON order_intents (client_order_id);
            """;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        await using var readVersion = _connection.CreateCommand();
        readVersion.CommandText = "SELECT version FROM schema_meta WHERE id = 1;";
        var existing = await readVersion.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            await using var insert = _connection.CreateCommand();
            insert.CommandText = "INSERT INTO schema_meta (id, version) VALUES (1, $v);";
            insert.Parameters.AddWithValue("$v", CurrentSchemaVersion);
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        else if (Convert.ToInt32(existing, System.Globalization.CultureInfo.InvariantCulture) != CurrentSchemaVersion)
        {
            throw new InvalidOperationException("Unsupported journal schema version.");
        }

        await using var maxSeq = _connection.CreateCommand();
        maxSeq.CommandText = "SELECT COALESCE(MAX(sequence_number), 0) FROM order_intents;";
        var max = Convert.ToInt64(await maxSeq.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        _nextSequence = max + 1;
    }
}