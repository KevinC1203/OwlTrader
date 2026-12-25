namespace QuantTrading.Adapters.Fubon.Tests;

using QuantTrading.Adapters.Fubon;
using QuantTrading.Domain;

public sealed class FubonNeoBooksDepthParserTests
{
    [Fact]
    public void REQ_ChartDepth_ParseBooks_ExtractsUpToFiveLevels()
    {
        const string json = """
            {
              "data": {
                "symbol": "FITX",
                "lastPrice": 21050,
                "time": 1700000000000,
                "bids": [
                  { "price": 21049, "size": 10 },
                  { "price": 21048, "size": 5 }
                ],
                "asks": [
                  { "price": 21051, "size": 8 },
                  { "price": 21052, "size": 3 }
                ]
              }
            }
            """;

        var ok = FubonNeoBooksMessageParser.TryParseDepthSnapshot(
            json,
            specifications: null,
            () => new UtcNanoseconds(0),
            out var snap);

        Assert.True(ok);
        Assert.NotNull(snap);
        Assert.Equal("FITX", snap.InstrumentId);
        Assert.Equal(21050m, snap.Ltp);
        Assert.Equal(2, snap.Bids.Count);
        Assert.Equal(2, snap.Asks.Count);
        Assert.Equal(21049m, snap.Bids[0].Price);
        Assert.Equal(10m, snap.Bids[0].Size);
    }
}