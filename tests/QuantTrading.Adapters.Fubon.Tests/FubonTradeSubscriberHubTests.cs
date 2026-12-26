using QuantTrading.Adapters.Fubon;
using QuantTrading.Domain;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonTradeSubscriberHubTests
{
    [Fact]
    public async Task REQ_Parity_AC08_Gateway_DedupesIdenticalSubscribeTradesHandler()
    {
        var gateway = new FixtureFubonQuoteGateway([], []);
        await gateway.ConnectAsync(new FubonNeoConnectionOptions
        {
            UserId = "u",
            Password = "p",
            CertPath = "c",
            CertPassword = "cp",
            BranchNo = "1",
            AccountNumber = "1",
            AccountName = "n",
            AccountType = "futopt",
        }, CancellationToken.None);
        var instrument = new FubonDirectoryEntry
        {
            InstrumentId = "TXFA6",
            AssetClass = FubonQuoteAssetClass.Future,
            BrokerSymbol = "TXFA6",
            Name = "tx",
            Product = "TXF",
            ContractMonth = "202701",
            Exchange = "TAIFEX",
        };
        var seen = 0;
        void Handler(TradeTick _) => seen++;
        await gateway.SubscribeTradesAsync(instrument, "regular", Handler, CancellationToken.None);
        await gateway.SubscribeTradesAsync(instrument, "regular", Handler, CancellationToken.None);
        gateway.PublishTrade(new TradeTick
        {
            InstrumentId = new InstrumentId("TXFA6"),
            Price = new Price(1),
            Quantity = new Quantity(2),
            EventTimestamp = new UtcNanoseconds(1),
            ReceiveTimestamp = new UtcNanoseconds(1),
        });
        Assert.Equal(1, seen);
    }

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