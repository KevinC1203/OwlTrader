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

    /// <summary>Optional QuoteManager source namespace (e.g. fubon, taifex, custom). Legacy flat layout is used when null.</summary>
    public string? StorageSourceId { get; init; }
}

public sealed record TradeQuery
{
    public required InstrumentId InstrumentId { get; init; }

    public required UtcNanoseconds StartInclusive { get; init; }

    public required UtcNanoseconds EndExclusive { get; init; }

    public string? StorageSourceId { get; init; }
}

public sealed record CatalogImportRequest
{
    public string? ProfilePath { get; init; }

    public string? ProfileId { get; init; }

    public string? ImportProfilesDirectory { get; init; }

    public required string SourceFilePath { get; init; }

    public InstrumentId? InstrumentId { get; init; }

    /// <summary>Target QuoteManager namespace; defaults to custom for profile imports when null.</summary>
    public string? StorageSourceId { get; init; }

    public string? StorageSymbolCode { get; init; }
}

public sealed record CatalogValidationIssue(string Code, string Message, int? SourceLine = null);

public sealed class CatalogImportValidationReport
{
    public CatalogImportValidationReport(IReadOnlyList<CatalogValidationIssue> issues)
    {
        Issues = issues ?? throw new ArgumentNullException(nameof(issues));
    }

    public IReadOnlyList<CatalogValidationIssue> Issues { get; }

    public bool HasBlockingIssues => Issues.Count > 0;
}

public sealed record CatalogImportResult
{
    public required int AcceptedRows { get; init; }

    public required int RejectedRows { get; init; }

    public required CatalogImportValidationReport ValidationReport { get; init; }

    public string? OutputParquetPath { get; init; }

    public int DatasetManifestVersion { get; init; }

    public bool Succeeded => OutputParquetPath is not null;
}