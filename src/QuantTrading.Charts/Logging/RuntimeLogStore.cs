namespace QuantTrading.Charts.Logging;

using QuantTrading.Abstractions.RuntimeLogging;

public sealed class RuntimeLogStore : IRuntimeLogSink
{
    private readonly object _gate = new();
    private readonly RuntimeLogEntry[] _buffer;
    private long _nextId = 1;
    private int _count;
    private int _head;

    public RuntimeLogStore(int capacity = 3000)
    {
        if (capacity < 100)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be at least 100.");
        }

        _buffer = new RuntimeLogEntry[capacity];
    }

    public int Capacity => _buffer.Length;

    public long LatestId
    {
        get
        {
            lock (_gate)
            {
                return _nextId - 1;
            }
        }
    }

    public RuntimeLogEntry Append(
        RuntimeLogCategory category,
        RuntimeLogLevel level,
        string source,
        string message,
        object? detail = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        var redactedMessage = RuntimeLogRedactor.RedactMessage(message);
        var redactedDetail = RuntimeLogRedactor.RedactDetail(detail);
        var entry = new RuntimeLogEntry(
            0,
            DateTimeOffset.UtcNow,
            category,
            level,
            source.Trim(),
            redactedMessage.Trim(),
            redactedDetail);

        lock (_gate)
        {
            entry = entry with { Id = _nextId++ };
            _buffer[_head] = entry;
            _head = (_head + 1) % _buffer.Length;
            if (_count < _buffer.Length)
            {
                _count++;
            }
        }

        return entry;
    }

    public IReadOnlyList<RuntimeLogEntry> Query(RuntimeLogQueryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var limit = Math.Clamp(options.Limit, 1, 5000);
        lock (_gate)
        {
            var snapshot = SnapshotUnordered();
            IEnumerable<RuntimeLogEntry> query = snapshot;
            if (options.SinceId > 0)
            {
                query = query.Where(e => e.Id > options.SinceId);
            }

            if (options.Category is { } category)
            {
                query = query.Where(e => e.Category == category);
            }

            if (options.MinLevel is { } minLevel)
            {
                query = query.Where(e => e.Level >= minLevel);
            }

            if (!string.IsNullOrWhiteSpace(options.SearchQuery))
            {
                var q = options.SearchQuery.Trim();
                query = query.Where(e =>
                    e.Message.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || e.Source.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || (e.Detail?.ToString()?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false));
            }

            return query
                .OrderBy(e => e.Id)
                .TakeLast(limit)
                .ToList();
        }
    }

    public void Clear(RuntimeLogCategory? category = null)
    {
        lock (_gate)
        {
            if (category is null)
            {
                Array.Clear(_buffer, 0, _buffer.Length);
                _count = 0;
                _head = 0;
                return;
            }

            if (_count == 0)
            {
                return;
            }

            var kept = SnapshotUnordered().Where(e => e.Category != category).OrderBy(e => e.Id).ToList();
            Array.Clear(_buffer, 0, _buffer.Length);
            _count = 0;
            _head = 0;
            foreach (var entry in kept)
            {
                _buffer[_head] = entry;
                _head = (_head + 1) % _buffer.Length;
                _count++;
            }
        }
    }

    internal IReadOnlyList<RuntimeLogEntry> SnapshotUnordered()
    {
        if (_count == 0)
        {
            return Array.Empty<RuntimeLogEntry>();
        }

        var items = new RuntimeLogEntry[_count];
        var start = _count < _buffer.Length ? 0 : _head;
        for (var i = 0; i < _count; i++)
        {
            items[i] = _buffer[(start + i) % _buffer.Length];
        }

        return items;
    }
}