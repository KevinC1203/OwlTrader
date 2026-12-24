namespace QuantTrading.Adapters.Fubon;

using System.Globalization;
using System.Text.Json;
using QuantTrading.Abstractions;
using QuantTrading.Domain;

/// <summary>Parses Fubon futopt WebSocket <c>books</c> channel JSON (best bid/ask snapshot).</summary>
public static class FubonNeoBooksMessageParser
{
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

    private static bool TryBestLevel(
        JsonElement data,
        string side,
        out decimal price,
        out decimal size)
    {
        price = 0;
        size = 0;
        if (!data.TryGetProperty(side, out var levels) || levels.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var level in levels.EnumerateArray())
        {
            if (!level.TryGetProperty("price", out var priceEl) || !level.TryGetProperty("size", out var sizeEl))
            {
                continue;
            }

            price = priceEl.GetDecimal();
            size = sizeEl.GetDecimal();
            return true;
        }

        return false;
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