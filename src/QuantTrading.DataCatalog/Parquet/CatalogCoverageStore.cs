namespace QuantTrading.DataCatalog.Storage;

using System.Text.Json;

public sealed class CatalogCoverageStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _path;
    private readonly object _gate = new();

    public CatalogCoverageStore(string catalogRootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(catalogRootDirectory);
        _path = Path.Combine(Path.GetFullPath(catalogRootDirectory), "catalog.coverage.json");
    }

    public bool IsCovered(string instrumentId, string kind, string session, string tradingDay)
    {
        var doc = Load();
        return doc.Entries.Any(e =>
            string.Equals(e.InstrumentId, instrumentId, StringComparison.Ordinal)
            && string.Equals(e.Kind, kind, StringComparison.Ordinal)
            && string.Equals(e.Session, session, StringComparison.Ordinal)
            && (e.CoveredDays.Contains(tradingDay) || e.NoDataDays.Contains(tradingDay)));
    }

    public CatalogCoverageSnapshot GetSnapshot(string instrumentId, string kind)
    {
        var doc = Load();
        var entries = doc.Entries
            .Where(e =>
                string.Equals(e.InstrumentId, instrumentId, StringComparison.Ordinal)
                && string.Equals(e.Kind, kind, StringComparison.Ordinal))
            .ToList();
        var days = entries.SelectMany(e => e.CoveredDays).Distinct().OrderBy(d => d).ToList();
        return new CatalogCoverageSnapshot(
            instrumentId,
            kind,
            days.FirstOrDefault(),
            days.LastOrDefault(),
            entries.Select(e => e.Session).Distinct().ToList(),
            days.Count);
    }

    public void MarkCovered(string instrumentId, string kind, string session, string tradingDay) =>
        Mutate(instrumentId, kind, session, tradingDay, noData: false);

    public void MarkNoData(string instrumentId, string kind, string session, string tradingDay) =>
        Mutate(instrumentId, kind, session, tradingDay, noData: true);

    private void Mutate(string instrumentId, string kind, string session, string tradingDay, bool noData)
    {
        lock (_gate)
        {
            var doc = LoadUnlocked();
            var entry = doc.Entries.FirstOrDefault(e =>
                string.Equals(e.InstrumentId, instrumentId, StringComparison.Ordinal)
                && string.Equals(e.Kind, kind, StringComparison.Ordinal)
                && string.Equals(e.Session, session, StringComparison.Ordinal));
            if (entry is null)
            {
                entry = new CatalogCoverageEntry
                {
                    InstrumentId = instrumentId,
                    Kind = kind,
                    Session = session,
                };
                doc.Entries.Add(entry);
            }

            if (noData)
            {
                if (!entry.NoDataDays.Contains(tradingDay))
                {
                    entry.NoDataDays.Add(tradingDay);
                }
            }
            else if (!entry.CoveredDays.Contains(tradingDay))
            {
                entry.CoveredDays.Add(tradingDay);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(doc, JsonOptions));
        }
    }

    private CatalogCoverageDocument Load()
    {
        lock (_gate)
        {
            return LoadUnlocked();
        }
    }

    private CatalogCoverageDocument LoadUnlocked()
    {
        if (!File.Exists(_path))
        {
            return new CatalogCoverageDocument();
        }

        return JsonSerializer.Deserialize<CatalogCoverageDocument>(File.ReadAllText(_path), JsonOptions)
            ?? new CatalogCoverageDocument();
    }
}

public sealed class CatalogCoverageDocument
{
    public List<CatalogCoverageEntry> Entries { get; set; } = [];
}

public sealed class CatalogCoverageEntry
{
    public required string InstrumentId { get; init; }

    public required string Kind { get; init; }

    public required string Session { get; init; }

    public List<string> CoveredDays { get; set; } = [];

    public List<string> NoDataDays { get; set; } = [];
}

public sealed record CatalogCoverageSnapshot(
    string InstrumentId,
    string Kind,
    string? MinDay,
    string? MaxDay,
    IReadOnlyList<string> Sessions,
    int CoveredDayCount);
