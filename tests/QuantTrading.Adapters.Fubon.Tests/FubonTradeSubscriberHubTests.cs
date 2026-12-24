using QuantTrading.Adapters.Fubon;
using QuantTrading.Domain;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonTradeSubscriberHubTests
{
    [Fact]
    public void REQ012_AC04_SubscribeTrades_KeepsMultipleHandlers()
    {
        var hub = new FubonTradeSubscriberHub();
        var first = 0;
        var second = 0;
        hub.Subscribe(_ => first++);
        hub.Subscribe(_ => second++);

        var tick = new TradeTick
        {
            InstrumentId = new InstrumentId("TXFA6"),
            Price = new Price(1),
            Quantity = new Quantity(1),
            EventTimestamp = new UtcNanoseconds(1),
            ReceiveTimestamp = new UtcNanoseconds(1),
        };
        hub.Publish(tick);

        Assert.Equal(1, first);
        Assert.Equal(1, second);
    }

    [Fact]
    public void REQ012_Clear_RemovesHandlersOnDisconnect()
    {
        var hub = new FubonTradeSubscriberHub();
        var hits = 0;
        hub.Subscribe(_ => hits++);
        hub.Clear();
        hub.Publish(new TradeTick
        {
            InstrumentId = new InstrumentId("TXFA6"),
            Price = new Price(1),
            Quantity = new Quantity(1),
            EventTimestamp = new UtcNanoseconds(1),
            ReceiveTimestamp = new UtcNanoseconds(1),
        });

        Assert.Equal(0, hits);
    }
}