namespace QuantTrading.Domain;

public sealed record InstrumentQuery
{
    public VenueId? Venue { get; init; }

    public AssetClass? AssetClass { get; init; }

    public bool? IsTradable { get; init; }

    public bool IncludeContinuousSynthetic { get; init; }
}

public sealed record BarImportRequest
{
    public required InstrumentId InstrumentId { get; init; }

    public required BarType BarType { get; init; }

    public required string SourceFilePath { get; init; }

    public required string TimestampConvention { get; init; }
}

public sealed record BarQuery
{
    public required InstrumentId InstrumentId { get; init; }

    public required BarType BarType { get; init; }

    public required UtcNanoseconds StartInclusive { get; init; }

    public required UtcNanoseconds EndExclusive { get; init; }
}