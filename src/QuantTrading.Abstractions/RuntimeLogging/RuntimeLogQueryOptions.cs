namespace QuantTrading.Abstractions.RuntimeLogging;

public sealed record RuntimeLogQueryOptions(
    RuntimeLogCategory? Category = null,
    RuntimeLogLevel? MinLevel = null,
    long SinceId = 0,
    int Limit = 500,
    string? SearchQuery = null);