namespace QuantTrading.Application;

using QuantTrading.DataCatalog;

public static class BacktestHostFactory
{
    public static BacktestApplicationService CreateDefault(string repoRoot)
    {
        var options = new DataCatalogOptions
        {
            RootDirectory = Path.Combine(repoRoot, "data", "catalog"),
            InstrumentsConfigPath = Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json"),
        };
        return new BacktestApplicationService(options);
    }
}