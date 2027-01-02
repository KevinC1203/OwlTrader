namespace QuantTrading.Charts;

using QuantTrading.Strategy;

public static class ChartStrategyCatalogBridge
{
    public static IReadOnlyList<ChartRegisteredStrategyDto> FromCatalog(StrategyCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        catalog.Refresh();
        return catalog.EntriesByKind(StrategyKind.ChartBar).Select(Map).ToList();
    }

    private static ChartRegisteredStrategyDto Map(StrategyCatalogEntry entry) =>
        new(
            entry.Id,
            entry.DisplayName,
            entry.Description,
            entry.IsScript,
            entry.SourceFile,
            entry.Parameters.Select(p => new ChartStrategyParameterDto(
                p.Name,
                p.DisplayName,
                p.Kind.ToString(),
                p.DefaultValue,
                p.Min,
                p.Max,
                p.Step)).ToList());
}