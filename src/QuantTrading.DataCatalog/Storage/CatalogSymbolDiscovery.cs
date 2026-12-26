namespace QuantTrading.DataCatalog.Storage;

using System.Text.Json;
using QuantTrading.Abstractions;

public static class CatalogSymbolDiscovery
{
    private static readonly HashSet<string> KnownSourceIds = new(StringComparer.OrdinalIgnoreCase)
    {
        CatalogDataSourceIds.Fubon,
        CatalogDataSourceIds.Taifex,
        CatalogDataSourceIds.Custom,
    };

    public static IReadOnlyList<CatalogDiscoveredSymbol> Discover(string catalogRootDirectory)
    {
        if (string.IsNullOrWhiteSpace(catalogRootDirectory) || !Directory.Exists(catalogRootDirectory))
        {
            return [];
        }

        var found = new Dictionary<string, CatalogDiscoveredSymbol>(StringComparer.OrdinalIgnoreCase);
        var manifestPath = Path.Combine(catalogRootDirectory, "catalog.manifest.json");
        if (File.Exists(manifestPath))
        {
            try
            {
                var doc = JsonSerializer.Deserialize<CatalogManifestDocument>(File.ReadAllText(manifestPath));
                if (doc?.Datasets is not null)
                {
                    foreach (var entry in doc.Datasets)
                    {
                        if (string.IsNullOrWhiteSpace(entry.InstrumentId))
                        {
                            continue;
                        }

                        var key = ComposeKey(entry.StorageSourceId, entry.InstrumentId);
                        found[key] = new CatalogDiscoveredSymbol(
                            entry.InstrumentId,
                            null,
                            entry.Kind,
                            CatalogDataSourceIds.Normalize(entry.StorageSourceId));
                    }
                }
            }
            catch (JsonException)
            {
            }
        }

        ScanTree(catalogRootDirectory, "ticks", "tick", found);
        ScanTree(catalogRootDirectory, "bars", "bar", found);
        return found.Values.OrderBy(v => v.StorageSourceId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(v => v.InstrumentId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static IEnumerable<CatalogDiscoveredSymbol> Search(
        string catalogRootDirectory,
        string query,
        Func<string, string?>? resolveDisplayName = null,
        Func<string, string?>? resolveProductCode = null)
    {
        var q = query.Trim();
        foreach (var row in Discover(catalogRootDirectory))
        {
            var name = resolveDisplayName?.Invoke(row.InstrumentId);
            var product = resolveProductCode?.Invoke(row.InstrumentId);
            if (string.IsNullOrWhiteSpace(q)
                || SymbolSearchMatcher.Matches(q, row.InstrumentId, name, product)
                || (!string.IsNullOrWhiteSpace(row.StorageSourceId)
                    && SymbolSearchMatcher.Matches(q, row.StorageSourceId, null, null)))
            {
                yield return row with { DisplayName = name };
            }
        }
    }

    private static void ScanTree(
        string catalogRoot,
        string subdir,
        string kind,
        Dictionary<string, CatalogDiscoveredSymbol> found)
    {
        var root = Path.Combine(catalogRoot, subdir);
        if (!Directory.Exists(root))
        {
            return;
        }

        foreach (var topDir in Directory.EnumerateDirectories(root))
        {
            var topName = Path.GetFileName(topDir);
            if (string.IsNullOrWhiteSpace(topName))
            {
                continue;
            }

            if (KnownSourceIds.Contains(topName))
            {
                ScanSourceScopedTree(topDir, topName, kind, found);
                continue;
            }

            ScanLegacyInstrumentTree(topDir, topName, kind, found);
        }
    }

    private static void ScanSourceScopedTree(
        string sourceRoot,
        string sourceId,
        string kind,
        Dictionary<string, CatalogDiscoveredSymbol> found)
    {
        foreach (var instrumentDir in Directory.EnumerateDirectories(sourceRoot))
        {
            var code = Path.GetFileName(instrumentDir);
            if (string.IsNullOrWhiteSpace(code))
            {
                continue;
            }

            if (kind == "bar")
            {
                foreach (var barTypeDir in Directory.EnumerateDirectories(instrumentDir))
                {
                    if (File.Exists(Path.Combine(barTypeDir, "data.parquet")))
                    {
                        AddFound(found, sourceId, code, kind);
                        break;
                    }
                }

                continue;
            }

            if (File.Exists(Path.Combine(instrumentDir, "data.parquet")))
            {
                AddFound(found, sourceId, code, kind);
            }
        }
    }

    private static void ScanLegacyInstrumentTree(
        string instrumentDir,
        string instrumentId,
        string kind,
        Dictionary<string, CatalogDiscoveredSymbol> found)
    {
        if (kind == "bar")
        {
            foreach (var barTypeDir in Directory.EnumerateDirectories(instrumentDir))
            {
                if (File.Exists(Path.Combine(barTypeDir, "data.parquet")))
                {
                    AddFound(found, null, instrumentId, kind);
                    break;
                }
            }

            return;
        }

        if (File.Exists(Path.Combine(instrumentDir, "data.parquet")))
        {
            AddFound(found, null, instrumentId, kind);
        }
    }

    private static void AddFound(
        Dictionary<string, CatalogDiscoveredSymbol> found,
        string? sourceId,
        string code,
        string kind)
    {
        var key = ComposeKey(sourceId, code);
        found[key] = new CatalogDiscoveredSymbol(code, null, kind, CatalogDataSourceIds.Normalize(sourceId));
    }

    private static string ComposeKey(string? sourceId, string code)
    {
        var src = CatalogDataSourceIds.Normalize(sourceId);
        return string.IsNullOrEmpty(src) ? code : $"{src}/{code}";
    }
}