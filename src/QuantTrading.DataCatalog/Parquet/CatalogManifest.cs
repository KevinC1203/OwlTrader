namespace QuantTrading.DataCatalog.Storage;

public sealed class CatalogManifestDocument
{
    public int Version { get; set; } = 1;

    public List<CatalogDatasetEntry> Datasets { get; set; } = [];
}

public sealed class CatalogDatasetEntry
{
    public required string InstrumentId { get; init; }

    public string? StorageSourceId { get; init; }

    public required string Kind { get; init; }

    public string? BarType { get; init; }

    public required string ParquetPath { get; init; }

    public long RowCount { get; init; }

    public long? MinTimeNs { get; init; }

    public long? MaxTimeNs { get; init; }

    public string? ProfileId { get; init; }

    public string? SourceSha256 { get; init; }
}