using QuantTrading.Adapters.Fubon;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonHistoryJsonParserTests
{
    [Fact]
    public void REQ012_AC01_ParseFutOptTickers_MapsProductAndSymbolWithoutHardCodedList()
    {
        const string json =
            """
            {
              "data": [
                { "symbol": "TXFA6", "name": "臺股期貨", "product": "TXF", "contractMonth": "202601", "exchange": "TAIFEX" },
                { "symbol": "MXFA6", "name": "小型臺指", "product": "MXF", "contractMonth": "202601" }
              ]
            }
            """;

        var rows = FubonHistoryJsonParser.ParseFutOptTickers(json, FubonQuoteAssetClass.Future);

        Assert.Equal(2, rows.Count);
        Assert.Equal("TXFA6", rows[0].InstrumentId);
        Assert.Equal("TXF", rows[0].Product);
        Assert.Equal("MXFA6", rows[1].InstrumentId);
        Assert.Equal("MXF", rows[1].Product);
    }

    [Fact]
    public void REQ012_AC02_ParseFutOptTickers_NormalizesProductListedAsFullSymbol()
    {
        const string json =
            """
            {
              "data": [
                {
                  "symbol": "TXFA7",
                  "name": "臺股期貨",
                  "product": "TXFA7",
                  "endDate": "2027-01-20",
                  "exchange": "TAIFEX"
                }
              ]
            }
            """;

        var rows = FubonHistoryJsonParser.ParseFutOptTickers(json, FubonQuoteAssetClass.Future);

        Assert.Single(rows);
        Assert.Equal("TXF", rows[0].Product);
        Assert.Equal("202701", rows[0].ContractMonth);
    }

    [Fact]
    public void REQ012_ParseTrades_SkipsTrialAndAfterHoursSerial()
    {
        const string json =
            """
            {
              "data": [
                { "time": 1700000000000000, "price": 21000, "size": 1, "serial": 1 },
                { "time": 1700000001000000, "price": 21001, "size": 1, "serial": 99999999 },
                { "time": 1700000002000000, "price": 21002, "size": 1, "serial": 2, "isTrial": true }
              ]
            }
            """;

        var rows = FubonHistoryJsonParser.ParseTrades(json);

        Assert.Single(rows);
        Assert.Equal(21000m, rows[0].Price);
    }
}
