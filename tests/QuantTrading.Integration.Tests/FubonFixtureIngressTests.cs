namespace QuantTrading.Integration.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Domain;
using QuantTrading.Live;
using QuantTrading.Risk;

public sealed class FubonFixtureIngressTests
{
    [Fact]
    public async Task Live_fixture_runtime_posts_market_data_without_direct_cache_mutation()
    {
        await using var runtime = LiveRuntime.Create(
            new IngressProbeStrategy(),
            new RiskLimits { MaxNetPosition = 5, MaxOrderQuantity = 5 },
            [
                new TradeMarketDataEvent
                {
                    Envelope = new EventEnvelope
                    {
                        EventId = EventId.New(),
                        EventTimestampNs = 50,
                        ReceiveTimestampNs = 60,
                        Source = "fixture",
                    },
                    Kind = MarketDataEventKind.TradeReceived,
                    Trade = new TradeTick
                    {
                        InstrumentId = new InstrumentId("TX"),
                        Price = new Price(18000),
                        Quantity = new Quantity(2),
                        EventTimestamp = new UtcNanoseconds(50),
                        ReceiveTimestamp = new UtcNanoseconds(60),
                    },
                },
            ]);
        await runtime.RunAsync(CancellationToken.None).ConfigureAwait(true);
        var trade = runtime.Kernel.MarketData.GetLastTrade(new InstrumentId("TX"));
        Assert.NotNull(trade);
        Assert.Equal(2, trade.Quantity.Value);
    }
}