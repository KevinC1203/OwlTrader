namespace QuantTrading.DataCatalog.Storage;

using System.Text.Json;
using QuantTrading.Abstractions;

public sealed record CatalogDiscoveredSymbol(
    string InstrumentId,
    string? DisplayName,
    string Kind);

public static class CatalogSymbolDiscovery
{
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

                        found[entry.InstrumentId] = new CatalogDiscoveredSymbol(
                            entry.InstrumentId,
                            null,
                            entry.Kind);
                    }
                }
            }
            catch (JsonException)
            {
            }
        }

        ScanTree(catalogRootDirectory, "ticks", "tick", found);
        ScanTree(catalogRootDirectory, "bars", "bar", found);
        return found.Values.OrderBy(v => v.InstrumentId, StringComparer.OrdinalIgnoreCase).ToList();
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
                || SymbolSearchMatcher.Matches(q, row.InstrumentId, name, product))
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

        foreach (var instrumentDir in Directory.EnumerateDirectories(root))
        {
            var instrumentId = Path.GetFileName(instrumentDir);
            if (string.IsNullOrWhiteSpace(instrumentId))
            {
                continue;
            }

            var parquet = Path.Combine(instrumentDir, "data.parquet");
            if (kind == "bar")
            {
                foreach (var barTypeDir in Directory.EnumerateDirectories(instrumentDir))
                {
                    var barParquet = Path.Combine(barTypeDir, "data.parquet");
                    if (File.Exists(barParquet))
                    {
                        found[instrumentId] = new CatalogDiscoveredSymbol(instrumentId, null, kind);
                        break;
                    }
                }

                continue;
            }

            if (File.Exists(parquet))
            {
                found[instrumentId] = new CatalogDiscoveredSymbol(instrumentId, null, kind);
            }
        }
    }
}