namespace QuantTrading.Abstractions.RuntimeLogging;

public interface IRuntimeLogSink
{
    RuntimeLogEntry Append(RuntimeLogCategory category, RuntimeLogLevel level, string source, string message, object? detail = null);

    IReadOnlyList<RuntimeLogEntry> Query(RuntimeLogQueryOptions options);

    void Clear(RuntimeLogCategory? category = null);

    long LatestId { get; }
}