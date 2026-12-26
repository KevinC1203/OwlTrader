namespace QuantTrading.DataCatalog.Storage;

public sealed record CatalogDiscoveredSymbol(
    string InstrumentId,
    string? DisplayName,
    string Kind,
    string? StorageSourceId = null);