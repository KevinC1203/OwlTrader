namespace QuantTrading.Adapters.Fubon;

using System.Globalization;
using System.Text.Json;
using QuantTrading.Abstractions;
using QuantTrading.Domain;

/// <summary>Parses Fubon futopt WebSocket <c>trades</c> channel JSON (fubon-market-data.md).</summary>
public static class FubonNeoTradeMessageParser
{
    public static IReadOnlyList<TradeMarketDataEvent> ParseTradesMessage(
        string json,
        IInstrumentSpecificationSource? specifications,
        Func<UtcNanoseconds> clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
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

        if (!data.TryGetProperty("trades", out var trades) || trades.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var instrumentId = ResolveInstrumentId(brokerSymbol, specifications);
        var receive = clock();
        var sourceSerial = data.TryGetProperty("serial", out var serialEl) && serialEl.TryGetInt64(out var serial)
            ? serial
            : (long?)null;
        var eventNs = ParseMicrosTimestamp(data, receive);

        var isSpreadSymbol = brokerSymbol.Contains('/', StringComparison.Ordinal);
        var events = new List<TradeMarketDataEvent>();
        foreach (var trade in trades.EnumerateArray())
        {
            if (!trade.TryGetProperty("price", out var priceEl)
                || !trade.TryGetProperty("size", out var sizeEl))
            {
                continue;
            }

            var price = priceEl.GetDecimal();
            var size = sizeEl.GetDecimal();
            if ((!isSpreadSymbol && price <= 0) || size <= 0)
            {
                continue;
            }

            events.Add(new TradeMarketDataEvent
            {
                Envelope = MarketDataEnvelopeFactory.Create(instrumentId, eventNs, receive, "fubon-neo-ws"),
                Kind = MarketDataEventKind.TradeReceived,
                Trade = new TradeTick
                {
                    InstrumentId = instrumentId,
                    Price = new Price(price),
                    Quantity = new Quantity(size),
                    EventTimestamp = eventNs,
                    ReceiveTimestamp = receive,
                    SourceSequence = sourceSerial,
                    IsTrial = false,
                },
            });
        }

        return events;
    }

    private static InstrumentId ResolveInstrumentId(string brokerSymbol, IInstrumentSpecificationSource? specifications)
    {
        _ = specifications;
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

internal static class MarketDataEnvelopeFactory
{
    public static EventEnvelope Create(
        InstrumentId instrumentId,
        UtcNanoseconds eventNs,
        UtcNanoseconds receiveNs,
        string source)
    {
        _ = instrumentId;
        return new EventEnvelope
        {
            EventId = new EventId(Guid.NewGuid()),
            SequenceNumber = 0,
            EventTimestampNs = eventNs.Value,
            ReceiveTimestampNs = receiveNs.Value,
            Source = source,
            SchemaVersion = 1,
        };
    }
}