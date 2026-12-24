namespace QuantTrading.Adapters.Fubon.Tests;

using QuantTrading.Domain;

public sealed class FubonNeoBooksMessageParserTests
{
    [Fact]
    public void ParseBooksMessage_emits_best_bid_ask_quote()
    {
        const string sample = """
            {
              "data": {
                "symbol": "TXF",
                "expiryDate": "2026/12",
                "bids": [ { "price": 20000, "size": 2 } ],
                "asks": [ { "price": 20001, "size": 3 } ]
              }
            }
            """;

        var events = FubonNeoBooksMessageParser.ParseBooksMessage(
            sample,
            null,
            () => new UtcNanoseconds(1));

        var quote = Assert.Single(events);
        Assert.Equal(MarketDataEventKind.QuoteReceived, quote.Kind);
        Assert.Equal(20000m, quote.Quote.BidPrice.Value);
        Assert.Equal(20001m, quote.Quote.AskPrice.Value);
        Assert.Equal("TXF-202612", quote.Quote.InstrumentId.Value);
    }
}