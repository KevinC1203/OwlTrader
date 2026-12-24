namespace QuantTrading.Adapters.Fubon;

using System.Globalization;
using System.Text.Json;
using QuantTrading.Domain;

public static class FubonHistoryJsonParser
{
    public static IReadOnlyList<FubonDirectoryEntry> ParseFutOptTickers(string json, FubonQuoteAssetClass assetClass)
    {
        using var doc = JsonDocument.Parse(json);
        if (!TryDataArray(doc.RootElement, out var data))
        {
            return [];
        }

        var list = new List<FubonDirectoryEntry>();
        foreach (var row in data.EnumerateArray())
        {
            var symbol = ReadString(row, "symbol");
            if (string.IsNullOrWhiteSpace(symbol) || symbol.Contains('/', StringComparison.Ordinal))
            {
                continue;
            }

            var rawProduct = ReadString(row, "product");
            var rawContractMonth = ReadString(row, "contractMonth") ?? ReadString(row, "endDate");
            var (product, contractMonth) = FubonFutOptSymbolCodec.NormalizeHistoricalMetadata(
                symbol,
                assetClass,
                rawProduct,
                rawContractMonth);
            list.Add(new FubonDirectoryEntry
            {
                InstrumentId = symbol,
                AssetClass = assetClass,
                BrokerSymbol = symbol,
                Name = ReadString(row, "name") ?? symbol,
                Product = product,
                ContractMonth = contractMonth,
                StrikePrice = ReadDecimal(row, "strikePrice"),
                CallPut = ReadString(row, "callPut"),
                Exchange = ReadString(row, "exchange") ?? "TAIFEX",
                EndDate = ReadString(row, "endDate"),
                Continuous = symbol.Contains('!', StringComparison.Ordinal),
            });
        }

        return list;
    }

    public static IReadOnlyList<FubonDirectoryEntry> ParseStockTickers(string json, string exchange)
    {
        using var doc = JsonDocument.Parse(json);
        if (!TryDataArray(doc.RootElement, out var data))
        {
            return [];
        }

        var list = new List<FubonDirectoryEntry>();
        foreach (var row in data.EnumerateArray())
        {
            var symbol = ReadString(row, "symbol");
            if (string.IsNullOrWhiteSpace(symbol))
            {
                continue;
            }

            list.Add(new FubonDirectoryEntry
            {
                InstrumentId = symbol,
                AssetClass = FubonQuoteAssetClass.Stock,
                BrokerSymbol = symbol,
                Name = ReadString(row, "name") ?? symbol,
                Exchange = exchange,
            });
        }

        return list;
    }

    public static IReadOnlyList<FubonHistoryBar> ParseCandles(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!TryDataArray(doc.RootElement, out var data))
        {
            return [];
        }

        var list = new List<FubonHistoryBar>();
        foreach (var row in data.EnumerateArray())
        {
            if (!TryReadBarTime(row, out var start)
                || !TryReadDecimal(row, "open", out var open)
                || !TryReadDecimal(row, "high", out var high)
                || !TryReadDecimal(row, "low", out var low)
                || !TryReadDecimal(row, "close", out var close))
            {
                continue;
            }

            var volume = ReadDecimal(row, "volume") ?? 0m;
            if (open <= 0 || high <= 0 || low <= 0 || close <= 0)
            {
                continue;
            }

            list.Add(new FubonHistoryBar
            {
                StartTaipei = start,
                Open = open,
                High = high,
                Low = low,
                Close = close,
                Volume = volume,
            });
        }

        return list;
    }

    public static IReadOnlyList<FubonHistoryTick> ParseTrades(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!TryDataArray(doc.RootElement, out var data))
        {
            return [];
        }

        var list = new List<FubonHistoryTick>();
        foreach (var row in data.EnumerateArray())
        {
            var serial = ReadInt64(row, "serial");
            if (serial == 99_999_999)
            {
                continue;
            }

            if (row.TryGetProperty("isTrial", out var trial) && trial.ValueKind == JsonValueKind.True)
            {
                continue;
            }

            if (!TryReadDecimal(row, "price", out var price) || price <= 0)
            {
                continue;
            }

            var size = ReadDecimal(row, "size") ?? ReadDecimal(row, "volume") ?? 0m;
            if (size <= 0)
            {
                continue;
            }

            var micros = ReadInt64(row, "time") ?? 0;
            if (micros <= 0)
            {
                continue;
            }

            list.Add(new FubonHistoryTick
            {
                TimeMicros = micros,
                Price = price,
                Size = size,
                Serial = serial,
            });
        }

        return list;
    }

    public static TradeTick ToTradeTick(FubonDirectoryEntry instrument, FubonHistoryTick tick, UtcNanoseconds receive)
    {
        var eventNs = new UtcNanoseconds(tick.TimeMicros * 1000L);
        return new TradeTick
        {
            InstrumentId = new InstrumentId(instrument.InstrumentId),
            Price = new Price(tick.Price),
            Quantity = new Quantity(tick.Size),
            EventTimestamp = eventNs,
            ReceiveTimestamp = receive,
            SourceSequence = tick.Serial,
            IsTrial = tick.IsTrial,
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

    private static bool TryReadBarTime(JsonElement row, out DateTimeOffset start)
    {
        start = default;
        var raw = ReadString(row, "date") ?? ReadString(row, "time");
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out start))
        {
            return true;
        }

        if (DateOnly.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            start = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(8));
            return true;
        }

        return false;
    }

    private static string? ReadString(JsonElement row, string name) =>
        row.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static decimal? ReadDecimal(JsonElement row, string name) =>
        TryReadDecimal(row, name, out var value) ? value : null;

    private static bool TryReadDecimal(JsonElement row, string name, out decimal value)
    {
        value = 0;
        if (!row.TryGetProperty(name, out var el))
        {
            return false;
        }

        if (el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out value))
        {
            return true;
        }

        return el.ValueKind == JsonValueKind.String
            && decimal.TryParse(el.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    private static long? ReadInt64(JsonElement row, string name)
    {
        if (!row.TryGetProperty(name, out var el))
        {
            return null;
        }

        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var number))
        {
            return number;
        }

        return el.ValueKind == JsonValueKind.String
            && long.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number)
            ? number
            : null;
    }
}
