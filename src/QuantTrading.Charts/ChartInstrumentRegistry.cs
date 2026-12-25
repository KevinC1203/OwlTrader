namespace QuantTrading.Charts;

using System.Text.Json;
using QuantTrading.Abstractions;

public sealed class ChartInstrumentRegistry
{
    private readonly IReadOnlyList<ChartSymbolEntry> _entries;

    private ChartInstrumentRegistry(IReadOnlyList<ChartSymbolEntry> entries) =>
        _entries = entries;

    public static ChartInstrumentRegistry LoadFromFile(string instrumentsConfigPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instrumentsConfigPath);
        using var stream = File.OpenRead(instrumentsConfigPath);
        using var doc = JsonDocument.Parse(stream);
        var exchange = doc.RootElement.TryGetProperty("exchange", out var ex)
            ? ex.GetString() ?? "TAIFEX"
            : "TAIFEX";
        var list = new List<ChartSymbolEntry>();
        if (doc.RootElement.TryGetProperty("products", out var products) && products.ValueKind == JsonValueKind.Array)
        {
            foreach (var product in products.EnumerateArray())
            {
                if (!product.TryGetProperty("productCode", out var codeEl))
                {
                    continue;
                }

                var code = codeEl.GetString();
                if (string.IsNullOrWhiteSpace(code))
                {
                    continue;
                }

                var name = product.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : null;
                var tick = ResolveMinTick(product);
                list.Add(new ChartSymbolEntry(code, exchange, name, tick, "future"));
            }
        }

        return new ChartInstrumentRegistry(list);
    }

    public ChartInstrumentRegistry WithCatalogInstruments(
        IEnumerable<(string Symbol, string Exchange, string? Name, string AssetClass)> extra)
    {
        var merged = _entries.ToList();
        foreach (var item in extra)
        {
            if (merged.Any(e => string.Equals(e.Symbol, item.Symbol, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            merged.Add(new ChartSymbolEntry(item.Symbol, item.Exchange, item.Name, 1m, item.AssetClass));
        }

        return new ChartInstrumentRegistry(merged);
    }

    public decimal? TryGetTickSize(string symbol)
    {
        var entry = _entries.FirstOrDefault(e =>
            string.Equals(e.Symbol, symbol, StringComparison.OrdinalIgnoreCase));
        return entry?.TickSize;
    }

    public IReadOnlyList<ChartSymbolEntry> Search(string query, int maxResults = 20)
    {
        query = query.Trim();
        if (query.Length == 0)
        {
            return _entries.Take(maxResults).ToList();
        }

        return _entries
            .Where(e => SymbolSearchMatcher.Matches(query, e.Symbol, e.Name))
            .OrderByDescending(e => SymbolSearchMatcher.ComputeMatchScore(query, e.Symbol, e.Name))
            .ThenBy(e => e.Symbol, StringComparer.OrdinalIgnoreCase)
            .Take(maxResults)
            .ToList();
    }

    private static decimal ResolveMinTick(JsonElement product)
    {
        if (!product.TryGetProperty("tickTable", out var table) || table.ValueKind != JsonValueKind.Array)
        {
            return 1m;
        }

        foreach (var row in table.EnumerateArray())
        {
            if (row.TryGetProperty("tick", out var tickEl) && tickEl.TryGetDecimal(out var tick))
            {
                return tick;
            }
        }

        return 1m;
    }
}

public sealed record ChartSymbolEntry(
    string Symbol,
    string Exchange,
    string? Name,
    decimal TickSize,
    string AssetClass = "future");