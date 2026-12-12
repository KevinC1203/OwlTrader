namespace QuantTrading.DataEngine.Tests;

using QuantTrading.Cache;
using QuantTrading.Domain;

public sealed class DataEngineTests
{
    private static readonly InstrumentId Instrument = new("TX-202612");

    [Fact]
    public void DataEngine_routes_trade_to_cache_when_subscribed()
    {
        var cache = new MarketDataCache();
        var engine = new DataEngine(cache);
        engine.Subscribe(Instrument, MarketDataType.Trade);
        var trade = CreateTrade(1, 100, 1, sourceSequence: 1);
        engine.Process(WrapTrade(trade));

        Assert.Equal(100, cache.GetLastTrade(Instrument)!.Price.Value);
    }

    [Fact]
    public void DataEngine_skips_duplicate_source_sequence()
    {
        var cache = new MarketDataCache();
        var engine = new DataEngine(cache);
        engine.Subscribe(Instrument, MarketDataType.Trade);
        engine.Process(WrapTrade(CreateTrade(1, 100, 1, sourceSequence: 5)));
        engine.Process(WrapTrade(CreateTrade(2, 200, 1, sourceSequence: 5)));

        Assert.Equal(100, cache.GetLastTrade(Instrument)!.Price.Value);
    }

    [Fact]
    public void DataEngine_detects_source_sequence_gap()
    {
        var cache = new MarketDataCache();
        var engine = new DataEngine(cache);
        engine.Subscribe(Instrument, MarketDataType.Trade);
        engine.Process(WrapTrade(CreateTrade(1, 100, 1, sourceSequence: 1)));
        engine.Process(WrapTrade(CreateTrade(2, 101, 1, sourceSequence: 4)));

        Assert.True(cache.HasGap(Instrument));
    }

    [Fact]
    public void REQ001_AC05_Reconnect_marks_gap_and_accepts_new_serial_stream()
    {
        var cache = new MarketDataCache();
        var engine = new DataEngine(cache);
        engine.Subscribe(Instrument, MarketDataType.Trade);
        engine.Process(WrapTrade(CreateTrade(1, 100, 1, sourceSequence: 2)));
        Assert.False(cache.HasGap(Instrument));

        engine.NotifyMarketDataReconnect(Instrument);
        Assert.True(cache.HasGap(Instrument));

        engine.Process(WrapTrade(CreateTrade(2, 101, 1, sourceSequence: 1)));
        Assert.Equal(101, cache.GetLastTrade(Instrument)!.Price.Value);
    }

    [Fact]
    public void DataEngine_closed_bar_emitted_once_when_minute_rolls()
    {
        var cache = new MarketDataCache();
        var closedCount = 0;
        var engine = new DataEngine(
            cache,
            publish: evt =>
            {
                if (evt is BarMarketDataEvent { Kind: MarketDataEventKind.BarClosed })
                {
                    closedCount++;
                }
            });
        engine.Subscribe(Instrument, MarketDataType.Bar);

        var minute = BarAggregation.FloorToMinute(1_700_000_000_000_000_000L);
        engine.Process(WrapTrade(CreateTrade(minute, 100, 1, 1)));
        engine.Process(WrapTrade(CreateTrade(minute + BarAggregation.NanosecondsPerMinute, 101, 1, 2)));

        Assert.Equal(1, closedCount);
        Assert.Equal(101, cache.GetLastBar(Instrument, BarAggregation.OneMinute)!.Close.Value);
    }

    private static TradeTick CreateTrade(long eventNs, decimal price, decimal qty, long sourceSequence) =>
        new()
        {
            InstrumentId = Instrument,
            Price = new Price(price),
            Quantity = new Quantity(qty),
            EventTimestamp = new UtcNanoseconds(eventNs),
            ReceiveTimestamp = new UtcNanoseconds(eventNs),
            SourceSequence = sourceSequence,
        };

    private static TradeMarketDataEvent WrapTrade(TradeTick trade) =>
        new()
        {
            Envelope = new EventEnvelope
            {
                EventId = EventId.New(),
                EventTimestampNs = trade.EventTimestamp.Value,
                ReceiveTimestampNs = trade.ReceiveTimestamp.Value,
                Source = "test",
            },
            Kind = MarketDataEventKind.TradeReceived,
            Trade = trade,
        };
}