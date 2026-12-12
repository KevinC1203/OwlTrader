namespace QuantTrading.Adapters.Fubon.Tests;

using QuantTrading.Domain;

public sealed class FubonNeoTradeMessageParserTests
{
    [Fact]
    public void REQ011_AC01_trade_message_parses_non_trial_ticks()
    {
        const string sample = """
            {
              "event":"data",
              "channel":"trades",
              "data":{
                "symbol":"TXFA4",
                "trades":[{"price":17540,"size":1}],
                "serial":159250,
                "time":1702956487023000
              }
            }
            """;

        var events = FubonNeoTradeMessageParser.ParseTradesMessage(
            sample,
            specifications: null,
            () => new UtcNanoseconds(1));
        Assert.Single(events);
        Assert.Equal(17540, events[0].Trade.Price.Value);
        Assert.Equal(1, events[0].Trade.Quantity.Value);
        Assert.Equal(159250, events[0].Trade.SourceSequence);
    }

    [Fact]
    public void REQ011_trial_trades_are_ignored_for_bar_pipeline()
    {
        const string sample = """
            {"event":"data","data":{"symbol":"TXFF6","isTrial":true,"trades":[{"price":1,"size":1}],"time":1}}
            """;
        var events = FubonNeoTradeMessageParser.ParseTradesMessage(sample, null, () => new UtcNanoseconds(1));
        Assert.Empty(events);
    }
}