namespace QuantTrading.DataCatalog.Import;

public sealed class MarketDataImportProfile
{
    public required string ProfileId { get; init; }

    public required string TargetKind { get; init; }

    public string? BarType { get; init; }

    public required string Delimiter { get; init; }

    public required bool HasHeader { get; init; }

    public string? Encoding { get; init; }

    public string? TimestampConvention { get; init; }

    public required TimestampProfile Timestamp { get; init; }

    public required ColumnProfile Columns { get; init; }

    public string? InstrumentColumn { get; init; }
}

public sealed class TimestampProfile
{
    public required string Column { get; init; }

    public required string Kind { get; init; }

    public string? TimeZone { get; init; }
}

public sealed class ColumnProfile
{
    public string? Open { get; init; }

    public string? High { get; init; }

    public string? Low { get; init; }

    public string? Close { get; init; }

    public string? Volume { get; init; }

    public string? Price { get; init; }

    public string? Quantity { get; init; }

    public string? ReceiveTimestamp { get; init; }
}