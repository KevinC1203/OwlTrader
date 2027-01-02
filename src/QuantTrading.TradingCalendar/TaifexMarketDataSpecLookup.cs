namespace QuantTrading.TradingCalendar;

using System.Text.Json;
using QuantTrading.Domain;

public sealed class TaifexMarketDataSpecLookup
{
    private static readonly Dictionary<string, string> FubonPrefixToProductCode = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TXF"] = "TX",
        ["FITX"] = "TX",
        ["MXF"] = "MTX",
        ["MTX"] = "MTX",
        ["MX"] = "MTX",
        ["FIMTX"] = "MTX",
        ["TMF"] = "TMF",
        ["TMX"] = "TMF",
        ["EXF"] = "TE",
        ["ZEF"] = "ZEF",
        ["FXF"] = "TF",
        ["ZFF"] = "ZFF",
    };

    private readonly Dictionary<string, TaifexProductSpecSnapshot> _byProductCode;
    private readonly Dictionary<string, TaifexProductSpecSnapshot> _byMarketDataPrefix;

    private TaifexMarketDataSpecLookup(
        Dictionary<string, TaifexProductSpecSnapshot> byProductCode,
        Dictionary<string, TaifexProductSpecSnapshot> byMarketDataPrefix)
    {
        _byProductCode = byProductCode;
        _byMarketDataPrefix = byMarketDataPrefix;
    }

    public static TaifexMarketDataSpecLookup Load(string instrumentsPath)
    {
        if (!File.Exists(instrumentsPath))
        {
            return new TaifexMarketDataSpecLookup([], []);
        }

        using var stream = File.OpenRead(instrumentsPath);
        using var doc = JsonDocument.Parse(stream);
        var byProductCode = new Dictionary<string, TaifexProductSpecSnapshot>(StringComparer.OrdinalIgnoreCase);
        var byMarketDataPrefix = new Dictionary<string, TaifexProductSpecSnapshot>(StringComparer.OrdinalIgnoreCase);
        if (!doc.RootElement.TryGetProperty("products", out var products) || products.ValueKind != JsonValueKind.Array)
        {
            return new TaifexMarketDataSpecLookup(byProductCode, byMarketDataPrefix);
        }

        foreach (var product in products.EnumerateArray())
        {
            var productCode = product.TryGetProperty("productCode", out var codeEl) ? codeEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(productCode))
            {
                continue;
            }

            var snapshot = ParseProduct(product, productCode);
            byProductCode[productCode] = snapshot;
            if (product.TryGetProperty("brokerSymbols", out var brokerEl)
                && brokerEl.TryGetProperty("marketData", out var mdEl))
            {
                var prefix = mdEl.GetString();
                if (!string.IsNullOrWhiteSpace(prefix))
                {
                    byMarketDataPrefix[prefix] = snapshot;
                }
            }
        }

        return new TaifexMarketDataSpecLookup(byProductCode, byMarketDataPrefix);
    }

    public TaifexProductSpecSnapshot? TryGetForProductCode(string? productCode)
    {
        if (string.IsNullOrWhiteSpace(productCode))
        {
            return null;
        }

        return _byProductCode.TryGetValue(productCode.Trim().ToUpperInvariant(), out var snap) ? snap : null;
    }

    public string? TryGetMarketDataPrefixForProductCode(string? productCode)
    {
        if (string.IsNullOrWhiteSpace(productCode))
        {
            return null;
        }

        var code = productCode.Trim().ToUpperInvariant();
        foreach (var pair in _byMarketDataPrefix)
        {
            if (string.Equals(pair.Value.ProductCode, code, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Key;
            }
        }

        return code switch
        {
            "TX" => "TXF",
            "MTX" => "MXF",
            "TMF" => "TMF",
            "TE" => "EXF",
            "TF" => "FXF",
            "ZEF" => "ZEF",
            "ZFF" => "ZFF",
            _ => null,
        };
    }

    public TaifexProductSpecSnapshot? TryGetForFubonProductPrefix(string? fubonProductPrefix)
    {
        if (string.IsNullOrWhiteSpace(fubonProductPrefix))
        {
            return null;
        }

        var prefix = fubonProductPrefix.Trim().ToUpperInvariant();
        if (_byMarketDataPrefix.TryGetValue(prefix, out var byMd))
        {
            return byMd;
        }

        if (FubonPrefixToProductCode.TryGetValue(prefix, out var mapped)
            && _byProductCode.TryGetValue(mapped, out var byAlias))
        {
            return byAlias;
        }

        return _byProductCode.TryGetValue(prefix, out var direct) ? direct : null;
    }

    public decimal? TryGetMultiplierForInstrument(InstrumentId instrumentId)
    {
        var value = instrumentId.Value?.Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string root;
        if (CalendarSpreadSymbol.TryParse(instrumentId, out var spread, out _))
        {
            root = spread!.ProductRoot;
        }
        else if (CalendarSpreadSymbol.TryExtractLegComponents(instrumentId, out var legRoot, out _))
        {
            root = legRoot;
        }
        else
        {
            var slash = value.IndexOf('/', StringComparison.Ordinal);
            var head = slash > 0 ? value[..slash].Trim() : value;
            var dash = head.IndexOf('-', StringComparison.Ordinal);
            if (dash > 0)
            {
                root = head[..dash].Trim();
            }
            else if (head.Length >= 5
                && char.IsAsciiLetter(head[^2])
                && char.IsAsciiDigit(head[^1]))
            {
                root = head[..^2];
            }
            else
            {
                root = head;
            }
        }

        var spec = TryGetForProductCode(root) ?? TryGetForFubonProductPrefix(root);
        return spec?.Multiplier is { } mult && mult > 0m ? mult : null;
    }

    public static string? ExtractFubonProductPrefix(string? brokerSymbol)
    {
        if (string.IsNullOrWhiteSpace(brokerSymbol))
        {
            return null;
        }

        var symbol = brokerSymbol.Trim().ToUpperInvariant();
        if (symbol.Contains('!', StringComparison.Ordinal))
        {
            return symbol[..Math.Min(3, symbol.Length)];
        }

        if (symbol.Length >= 3 && char.IsLetter(symbol[0]))
        {
            return symbol[..3];
        }

        return null;
    }

    private static TaifexProductSpecSnapshot ParseProduct(JsonElement product, string productCode)
    {
        var multiplier = product.TryGetProperty("multiplier", out var multEl) && multEl.TryGetDecimal(out var mult)
            ? mult
            : (decimal?)null;
        var currency = product.TryGetProperty("currency", out var curEl) ? curEl.GetString() : "TWD";
        var name = product.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : productCode;
        var tick = ResolvePrimaryTick(product);
        return new TaifexProductSpecSnapshot(productCode, name, multiplier, currency ?? "TWD", tick);
    }

    private static decimal? ResolvePrimaryTick(JsonElement product)
    {
        if (!product.TryGetProperty("tickTable", out var table) || table.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var row in table.EnumerateArray())
        {
            if (row.TryGetProperty("tick", out var tickEl) && tickEl.TryGetDecimal(out var tick) && tick > 0)
            {
                return tick;
            }
        }

        return null;
    }
}

public sealed record TaifexProductSpecSnapshot(
    string ProductCode,
    string? Name,
    decimal? Multiplier,
    string Currency,
    decimal? PrimaryTick);