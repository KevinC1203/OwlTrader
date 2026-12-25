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
        if (!TryBestLevel(data, "bids", out var bidPrice, out var bidSize)
            || !TryBestLevel(data, "asks", out var askPrice, out var askSize))
        {
            return [];
        }

        return
        [
            new QuoteMarketDataEvent
            {
                Envelope = MarketDataEnvelopeFactory.Create(instrumentId, eventNs, receive, "fubon-neo-ws-books"),
                Kind = MarketDataEventKind.QuoteReceived,
                Quote = new QuoteTick
                {
                    InstrumentId = instrumentId,
                    BidPrice = new Price(bidPrice),
                    AskPrice = new Price(askPrice),
                    BidSize = new Quantity(bidSize),
                    AskSize = new Quantity(askSize),
                    EventTimestamp = eventNs,
                    ReceiveTimestamp = receive,
                },
            },
        ];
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

            rows.Add(new FubonNeoDepthLevel(priceEl.GetDecimal(), sizeEl.GetDecimal()));
        }

        return rows;
    }

    private static bool TryBestLevel(
        JsonElement data,
        string side,
        out decimal price,
        out decimal size)
    {
        price = 0;
        size = 0;
        var levels = ParseLevels(data, side, 1);
        if (levels.Count == 0)
        {
            return false;
        }

        price = levels[0].Price;
        size = levels[0].Size;
        return true;
    }

    private static InstrumentId ResolveInstrumentId(
        string brokerSymbol,
        JsonElement data,
        IInstrumentSpecificationSource? specifications)
    {
        _ = specifications;
        if (data.TryGetProperty("expiryDate", out var expiryEl))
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