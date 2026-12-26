namespace QuantTrading.Backtest.BarHistorical;

using QuantTrading.DataCatalog.Storage;
using QuantTrading.Domain;

public static class SymbolDataSourceStorage
{
    public static string ResolveSourceId(SymbolDataSourceEntry source) =>
        source.SourceType switch
        {
            SymbolDataSourceType.LocalTaifexRpt => CatalogDataSourceIds.Taifex,
            SymbolDataSourceType.BrokerFubon => CatalogDataSourceIds.Fubon,
            SymbolDataSourceType.LocalSymbol => CatalogDataSourceIds.Custom,
            _ => CatalogDataSourceIds.Custom,
        };
}