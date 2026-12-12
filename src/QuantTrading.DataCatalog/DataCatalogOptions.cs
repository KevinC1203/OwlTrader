namespace QuantTrading.DataCatalog;

public sealed class DataCatalogOptions
{
    public required string RootDirectory { get; init; }

    public required string InstrumentsConfigPath { get; init; }
}