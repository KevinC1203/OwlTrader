namespace QuantTrading.Risk.Alerts;

public sealed record AlertMessage(
    AlertSeverity Severity,
    string Title,
    string Body,
    DateTimeOffset TimestampUtc);