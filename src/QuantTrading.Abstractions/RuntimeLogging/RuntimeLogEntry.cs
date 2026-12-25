namespace QuantTrading.Abstractions.RuntimeLogging;

public sealed record RuntimeLogEntry(
    long Id,
    DateTimeOffset TimestampUtc,
    RuntimeLogCategory Category,
    RuntimeLogLevel Level,
    string Source,
    string Message,
    object? Detail);