namespace QuantTrading.Core.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Core.Strategy;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy;

public sealed class StrategyHostBarForwardTests
{
    [Fact]
    public void REQ002_StrategyHost_ForwardsBarClosedToOnBar()
    {
        var probe = new BarProbeStrategy();
        var host = new StrategyHost();
        host.Attach(probe, new NullContext());

        var bar = new Bar
        {
            InstrumentId = new InstrumentId("TX"),
            BarType = BarAggregation.OneMinute,
            Open = new Price(1),
            High = new Price(1),
            Low = new Price(1),
            Close = new Price(1),
            Volume = new Quantity(1),
            StartTimestamp = new UtcNanoseconds(0),
            EndTimestamp = new UtcNanoseconds(60_000_000_000L),
            IsClosed = true,
            Source = "test",
        };

        host.OnMarketData(new BarMarketDataEvent
        {
            Envelope = new EventEnvelope
            {
                EventId = new EventId(Guid.NewGuid()),
                EventTimestampNs = bar.EndTimestamp.Value,
                ReceiveTimestampNs = bar.EndTimestamp.Value,
                Source = "test",
            },
            Kind = MarketDataEventKind.BarClosed,
            Bar = bar,
        });

        Assert.Equal(1, probe.BarCount);
    }

    [Fact]
    public void REQ002_StrategyHost_BarUpdated_WhenEvaluateOnTick_ForwardsToOnBar()
    {
        var probe = new TickBarProbeStrategy();
        var host = new StrategyHost();
        host.Attach(probe, new NullContext());
        var bar = SampleBar(closed: false);
        host.OnMarketData(new BarMarketDataEvent
        {
            Envelope = SampleEnvelope(bar.EndTimestamp.Value),
            Kind = MarketDataEventKind.BarUpdated,
            Bar = bar,
        });
        Assert.Equal(1, probe.BarCount);
    }

    private static EventEnvelope SampleEnvelope(long ts) =>
        new()
        {
            EventId = EventId.New(),
            EventTimestampNs = ts,
            ReceiveTimestampNs = ts,
            Source = "test",
        };

    private static Bar SampleBar(bool closed) =>
        new()
        {
            InstrumentId = new InstrumentId("TX"),
            BarType = BarAggregation.OneMinute,
            Open = new Price(1),
            High = new Price(1),
            Low = new Price(1),
            Close = new Price(1),
            Volume = new Quantity(1),
            StartTimestamp = new UtcNanoseconds(0),
            EndTimestamp = new UtcNanoseconds(60_000_000_000L),
            IsClosed = closed,
            Source = "test",
        };

    private sealed class TickBarProbeStrategy : StrategyBase
    {
        public int BarCount { get; private set; }

        public override bool EvaluateOnTick => true;

        public override void OnBar(Bar bar) => BarCount++;

        protected override void OnBarUpdate()
        {
        }
    }

    private sealed class BarProbeStrategy : IStrategy
    {
        public int BarCount { get; private set; }

        public string StrategyId => "probe";

        public void OnStart(IStrategyContext context) { }

        public void OnQuote(QuoteTick quote) { }

        public void OnTrade(TradeTick trade) { }

        public void OnBar(Bar bar) => BarCount++;

        public void OnOrderEvent(OrderEvent orderEvent) { }

        public void OnStop() { }
    }

    private sealed class NullContext : IStrategyContext
    {
        public IClock Clock => new QuantTrading.Core.Clock.BacktestClock(0);

        public IMarketDataView MarketData => throw new NotSupportedException();

        public IPortfolioView Portfolio => throw new NotSupportedException();

        public void Subscribe(InstrumentId instrumentId, MarketDataType dataType) { }

        public void SubmitOrder(OrderRequest request) { }

        public void CancelOrder(OrderId orderId) { }

        public void Log(StrategyLogLevel level, string message) { }
    }
}