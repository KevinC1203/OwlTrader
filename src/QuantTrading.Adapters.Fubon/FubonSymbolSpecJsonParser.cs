namespace QuantTrading.Adapters.Fubon;

using System.Globalization;
using System.Text.Json;

public static class FubonSymbolSpecJsonParser
{
    public static IReadOnlyList<FubonProductSpecEntry> ParseFutOptProducts(string json, FubonQuoteAssetClass assetClass)
    {
        using var doc = JsonDocument.Parse(json);
        if (!TryDataArray(doc.RootElement, out var data))
        {
            return [];
        }

        var list = new List<FubonProductSpecEntry>();
        foreach (var row in data.EnumerateArray())
        {
            var product = ReadString(row, "symbol") ?? ReadString(row, "product");
            if (string.IsNullOrWhiteSpace(product))
            {
                continue;
            }

            list.Add(new FubonProductSpecEntry
            {
                Product = product.Trim().ToUpperInvariant(),
                Name = ReadString(row, "name") ?? product,
                Exchange = ReadString(row, "exchange") ?? "TAIFEX",
                ContractSize = ReadDecimalAny(row, "contractSize", "multiplier", "contractMultiplier"),
                TickNum = ReadDecimalAny(row, "tickNum", "tick", "minTick", "tickSize", "priceTick"),
                Currency = ReadString(row, "tradingCurrency") ?? ReadString(row, "currency") ?? "TWD",
                UnderlyingSymbol = ReadString(row, "underlyingSymbol"),
                AssetClass = assetClass,
            });
        }

        return list;
    }

    public static FubonSymbolTickerSnapshot? ParseFutOptTicker(string json, string requestedSymbol)
    {
        using var doc = JsonDocument.Parse(json);
        var row = doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("data", out var data)
            ? data
            : doc.RootElement;
        if (row.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var symbol = ReadString(row, "symbol") ?? requestedSymbol;
        var rawProduct = ReadString(row, "product") ?? ReadString(row, "symbol");
        var rawContractMonth = ReadString(row, "contractMonth") ?? ReadString(row, "endDate");
        var (product, contractMonth) = FubonFutOptSymbolCodec.NormalizeHistoricalMetadata(
            symbol,
            FubonQuoteAssetClass.Future,
            rawProduct,
            rawContractMonth);
        return new FubonSymbolTickerSnapshot
        {
            Symbol = requestedSymbol,
            ResolvedSymbol = symbol,
            Name = ReadString(row, "name"),
            Product = product,
            ContractMonth = contractMonth,
            Exchange = ReadString(row, "exchange") ?? "TAIFEX",
            EndDate = ReadString(row, "endDate"),
            TickNum = ReadDecimalAny(row, "tickNum", "tick", "minTick", "tickSize", "priceTick"),
            ContractSize = ReadDecimalAny(row, "contractSize", "multiplier", "contractMultiplier"),
            Currency = ReadString(row, "tradingCurrency") ?? ReadString(row, "currency"),
            AssetClass = symbol.Contains('!', StringComparison.Ordinal) || product?.Length == 3
                ? FubonQuoteAssetClass.Future
                : FubonQuoteAssetClass.Future,
        };
    }

    public static FubonSymbolTickerSnapshot? ParseStockTicker(string json, string requestedSymbol, string? exchange)
    {
        using var doc = JsonDocument.Parse(json);
        var row = doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("data", out var data)
            ? data
            : doc.RootElement;
        if (row.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var symbol = ReadString(row, "symbol") ?? requestedSymbol;
        return new FubonSymbolTickerSnapshot
        {
            Symbol = requestedSymbol,
            ResolvedSymbol = symbol,
            Name = ReadString(row, "name"),
            Exchange = ReadString(row, "exchange") ?? exchange ?? "TWSE",
            Currency = ReadString(row, "currency") ?? "TWD",
            TickNum = ReadDecimal(row, "tickNum"),
            ContractSize = 1m,
            AssetClass = FubonQuoteAssetClass.Stock,
        };
    }

    private static bool TryDataArray(JsonElement root, out JsonElement data)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            data = root;
            return true;
        }

        if (root.TryGetProperty("data", out data) && data.ValueKind == JsonValueKind.Array)
        {
            return true;
        }

        data = default;
        return false;
    }

    private static string? ReadString(JsonElement row, string name) =>
        row.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static decimal? ReadDecimalAny(JsonElement row, params string[] names)
    {
        foreach (var name in names)
        {
            var value = ReadDecimal(row, name);
            if (value is not null)
            {
                return value;
            }
        }

        return null;
    }

    private static decimal? ReadDecimal(JsonElement row, string name)
    {
        if (!row.TryGetProperty(name, out var el))
        {
            return null;
        }

        if (el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out var value))
        {
            return value;
        }

        return el.ValueKind == JsonValueKind.String
            && decimal.TryParse(el.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out value)
            ? value
            : null;
    }
}