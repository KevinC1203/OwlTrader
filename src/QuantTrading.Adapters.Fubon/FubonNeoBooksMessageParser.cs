namespace QuantTrading.Adapters.Fubon;

using System.Globalization;
using System.Text.Json;
using QuantTrading.Abstractions;
using QuantTrading.Domain;

/// <summary>Parses Fubon futopt WebSocket <c>books</c> channel JSON (best bid/ask snapshot).</summary>
public static class FubonNeoBooksMessageParser
{
    private const int MaxDepthLevels = 5;

    /// <summary>Full depth (up to five levels per side) for chart DOM ladder.</summary>
    public static bool TryParseDepthSnapshot(
        string json,
        IInstrumentSpecificationSource? specifications,
        Func<UtcNanoseconds> clock,
        out FubonNeoDepthSnapshot? snapshot)
    {
        snapshot = null;
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        if (!json.Contains("\"bids\"", StringComparison.Ordinal) && !json.Contains("\"asks\"", StringComparison.Ordinal))
        {
            return false;
        }

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("data", out var data))
        {
            return false;
        }

        if (data.TryGetProperty("isTrial", out var trial) && trial.ValueKind == JsonValueKind.True)
        {
            return false;
        }

        if (!data.TryGetProperty("symbol", out var symbolProp))
        {
            return false;
        }

        var brokerSymbol = symbolProp.GetString();
        if (string.IsNullOrWhiteSpace(brokerSymbol))
        {
            return false;
        }

        var instrumentId = ResolveInstrumentId(brokerSymbol, data, specifications).Value;
        var bids = ParseLevels(data, "bids", MaxDepthLevels);
        var asks = ParseLevels(data, "asks", MaxDepthLevels);
        if (bids.Count == 0 && asks.Count == 0)
        {
            return false;
        }

        var ltp = 0m;
        if (data.TryGetProperty("lastPrice", out var ltpEl) && ltpEl.TryGetDecimal(out var parsedLtp))
        {
            ltp = parsedLtp;
        }
        else if (bids.Count > 0 && asks.Count > 0)
        {
            ltp = (bids[0].Price + asks[0].Price) / 2m;
        }
        else if (bids.Count > 0)
        {
            ltp = bids[0].Price;
        }
        else
        {
            ltp = asks[0].Price;
        }

        var eventNs = ParseMicrosTimestamp(data, clock());
        var timeSec = eventNs.Value / 1_000_000_000L;
        snapshot = new FubonNeoDepthSnapshot(instrumentId, ltp, bids, asks, timeSec);
        return true;
    }

    public static IReadOnlyList<QuoteMarketDataEvent> ParseBooksMessage(
        string json,
        IInstrumentSpecificationSource? specifications,
        Func<UtcNanoseconds> clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        if (!json.Contains("\"bids\"", StringComparison.Ordinal) && !json.Contains("\"asks\"", StringComparison.Ordinal))
        {
            return [];
        }

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("data", out var data))
        {
            return [];
        }

        if (data.TryGetProperty("isTrial", out var trial) && trial.ValueKind == JsonValueKind.True)
        {
            return [];
        }

        if (!data.TryGetProperty("symbol", out var symbolProp))
        {
            return [];
        }

        var brokerSymbol = symbolProp.GetString();
        if (string.IsNullOrWhiteSpace(brokerSymbol))
        {
            return [];
        }

        var instrumentId = ResolveInstrumentId(brokerSymbol, data, specifications);
        var receive = clock();
        var eventNs = ParseMicrosTimestamp(data, receive);
        var rawBids = ParseLevels(data, "bids", MaxDepthLevels);
        var rawAsks = ParseLevels(data, "asks", MaxDepthLevels);
        if (rawBids.Count == 0 || rawAsks.Count == 0)
        {
            return [];
        }

        var bids = ToOrderBookLevels(rawBids);
        var asks = ToOrderBookLevels(rawAsks);

        return
        [
            new QuoteMarketDataEvent
            {
                Envelope = MarketDataEnvelopeFactory.Create(instrumentId, eventNs, receive, "fubon-neo-ws-books"),
                Kind = MarketDataEventKind.QuoteReceived,
                Quote = new QuoteTick
                {
                    InstrumentId = instrumentId,
                    BidPrice = bids[0].Price,
                    AskPrice = asks[0].Price,
                    BidSize = bids[0].Size,
                    AskSize = asks[0].Size,
                    Bids = bids,
                    Asks = asks,
                    EventTimestamp = eventNs,
                    ReceiveTimestamp = receive,
                },
            },
        ];
    }

    private static IReadOnlyList<OrderBookLevel> ToOrderBookLevels(IReadOnlyList<FubonNeoDepthLevel> levels)
    {
        var result = new OrderBookLevel[levels.Count];
        for (var i = 0; i < levels.Count; i++)
        {
            result[i] = new OrderBookLevel(new Price(levels[i].Price), new Quantity(levels[i].Size));
        }

        return result;
    }

    private static IReadOnlyList<FubonNeoDepthLevel> ParseLevels(JsonElement data, string side, int maxLevels)
    {
        var rows = new List<FubonNeoDepthLevel>();
        if (!data.TryGetProperty(side, out var levels) || levels.ValueKind != JsonValueKind.Array)
        {
            return rows;
        }

        foreach (var level in levels.EnumerateArray())
        {
            if (rows.Count >= maxLevels)
            {
                break;
            }

            if (!level.TryGetProperty("price", out var priceEl) || !level.TryGetProperty("size", out var sizeEl))
            {
                continue;
            }

            if (!TryReadDecimal(priceEl, out var price) || !TryReadDecimal(sizeEl, out var size))
            {
                continue;
            }

            rows.Add(new FubonNeoDepthLevel(price, size));
        }

        return rows;
    }

    private static bool TryReadDecimal(JsonElement element, out decimal value)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetDecimal(out value))
        {
            return true;
        }

        if (element.ValueKind == JsonValueKind.String
            && decimal.TryParse(element.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out value))
        {
            return true;
        }

        value = 0m;
        return false;
    }

    private static InstrumentId ResolveInstrumentId(
        string brokerSymbol,
        JsonElement data,
        IInstrumentSpecificationSource? specifications)
    {
        _ = specifications;
        if (!brokerSymbol.Contains('/', StringComparison.Ordinal)
            && data.TryGetProperty("expiryDate", out var expiryEl))
        {
            var expiry = expiryEl.GetString();
            if (!string.IsNullOrWhiteSpace(expiry))
            {
                return FubonNeoInstrumentCodec.FromBrokerSymbol(brokerSymbol, expiry);
            }
        }

        return new InstrumentId(brokerSymbol);
    }

    private static UtcNanoseconds ParseMicrosTimestamp(JsonElement data, UtcNanoseconds fallback)
    {
        if (!data.TryGetProperty("time", out var timeEl))
        {
            return fallback;
        }

        if (timeEl.TryGetInt64(out var micros))
        {
            return new UtcNanoseconds(micros * 1000L);
        }

        if (timeEl.ValueKind == JsonValueKind.String
            && long.TryParse(timeEl.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out micros))
        {
            return new UtcNanoseconds(micros * 1000L);
        }

        return fallback;
    }
}