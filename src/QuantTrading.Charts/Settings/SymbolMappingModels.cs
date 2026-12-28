namespace QuantTrading.Charts.Settings;

public sealed class SymbolMappingDocument
{
    public int Version { get; set; } = 1;

    public Dictionary<string, BrokerSymbolMappingSet> Brokers { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
}

public sealed class BrokerSymbolMappingSet
{
    public List<SymbolMappingRow> Mappings { get; set; } = [];
}

public sealed class SymbolMappingRow
{
    public required string ChartSymbol { get; set; }

    /// <summary><c>manual</c> or <c>auto</c>.</summary>
    public required string Mode { get; set; }

    public string? OrderSymbol { get; set; }
}

public sealed class SymbolMappingExportDto
{
    public int Version { get; set; } = 1;

    public required string ClientId { get; set; }

    public required List<SymbolMappingRow> Mappings { get; set; }
}