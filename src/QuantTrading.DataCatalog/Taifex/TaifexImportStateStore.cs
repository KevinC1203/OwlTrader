namespace QuantTrading.DataCatalog.Taifex;

using System.Globalization;
using System.Text.Json;

public sealed class TaifexImportStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _path;
    private readonly object _gate = new();

    public TaifexImportStateStore(string catalogRootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(catalogRootDirectory);
        _path = Path.Combine(Path.GetFullPath(catalogRootDirectory), "taifex-daily-sales-import.json");
    }

    public bool IsTradingDayImported(DateOnly tradingDay)
    {
        lock (_gate)
        {
            return LoadUnlocked().ImportedTradingDays.Contains(tradingDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
    }

    public void MarkTradingDayImported(DateOnly tradingDay)
    {
        lock (_gate)
        {
            var doc = LoadUnlocked();
            var key = tradingDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!doc.ImportedTradingDays.Contains(key))
            {
                doc.ImportedTradingDays.Add(key);
                doc.ImportedTradingDays.Sort(StringComparer.Ordinal);
                SaveUnlocked(doc);
            }
        }
    }

    public IReadOnlyList<DateOnly> ListImportedTradingDays()
    {
        lock (_gate)
        {
            return LoadUnlocked().ImportedTradingDays
                .Select(d => DateOnly.Parse(d, CultureInfo.InvariantCulture))
                .OrderByDescending(d => d)
                .ToList();
        }
    }

    private TaifexImportStateDocument LoadUnlocked()
    {
        if (!File.Exists(_path))
        {
            return new TaifexImportStateDocument();
        }

        return JsonSerializer.Deserialize<TaifexImportStateDocument>(File.ReadAllText(_path), JsonOptions)
            ?? new TaifexImportStateDocument();
    }

    private void SaveUnlocked(TaifexImportStateDocument doc)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(doc, JsonOptions));
    }

    private sealed class TaifexImportStateDocument
    {
        public List<string> ImportedTradingDays { get; set; } = [];
    }
}