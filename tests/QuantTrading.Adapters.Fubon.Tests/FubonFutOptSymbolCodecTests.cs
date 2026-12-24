using QuantTrading.Adapters.Fubon;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonFutOptSymbolCodecTests
{
    [Fact]
    public void REQ012_AC02_Normalize_MapsMislabeledTickerProductAndEndDateToHistoricalKeys()
    {
        var (product, month) = FubonFutOptSymbolCodec.NormalizeHistoricalMetadata(
            "TXFA7",
            FubonQuoteAssetClass.Future,
            rawProduct: "TXFA7",
            rawContractMonth: "2027-01-20");

        Assert.Equal("TXF", product);
        Assert.Equal("202701", month);
    }

    [Fact]
    public void REQ012_Normalize_PreservesValidProductAndYyyyMmMonth()
    {
        var (product, month) = FubonFutOptSymbolCodec.NormalizeHistoricalMetadata(
            "TXFA6",
            FubonQuoteAssetClass.Future,
            rawProduct: "TXF",
            rawContractMonth: "202601");

        Assert.Equal("TXF", product);
        Assert.Equal("202601", month);
    }

    [Fact]
    public void REQ012_AC03_SortTradesChronologically_OrdersOldestFirst()
    {
        var ticks = new List<FubonHistoryTick>
        {
            new() { TimeMicros = 300, Serial = 3, Price = 3, Size = 1 },
            new() { TimeMicros = 100, Serial = 1, Price = 1, Size = 1 },
            new() { TimeMicros = 200, Serial = 2, Price = 2, Size = 1 },
        };

        var ordered = FubonFutOptSymbolCodec.SortTradesChronologically(ticks);

        Assert.Equal([1m, 2m, 3m], ordered.Select(t => t.Price).ToArray());
    }
}