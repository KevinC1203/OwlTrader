namespace QuantTrading.TradingCalendar;

public static class TaifexHolidayConfig
{
    public static TaifexHolidayCalendar LoadForRepository(string repoRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        var configDir = Path.Combine(repoRoot, "config");
        if (Directory.Exists(configDir) && Directory.EnumerateFiles(configDir, "taifex-holidays-*.json").Any())
        {
            return TaifexHolidayCalendar.LoadFromDirectory(configDir);
        }

        var docsDir = Path.Combine(repoRoot, "docs", "config");
        if (Directory.Exists(docsDir) && Directory.EnumerateFiles(docsDir, "taifex-holidays-*.json").Any())
        {
            return TaifexHolidayCalendar.LoadFromDirectory(docsDir);
        }

        var legacy = Path.Combine(docsDir, "taifex-holidays-2026.json");
        return TaifexHolidayCalendar.LoadFromFile(legacy);
    }
}