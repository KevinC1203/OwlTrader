using QuantTrading.Adapters.Fubon;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonSymbolSpecJsonParserTests
{
    [Fact]
    public void REQ_SymbolBrokerSpec_AC01_ParseFutOptProducts_MapsLiveFubonFieldNames()
    {
        const string json =
            """
            {
              "data": [
                {
                  "symbol": "TXF",
                  "name": "臺股期貨",
                  "contractSize": 200,
                  "tickNum": 1,
                  "tradingCurrency": "TWD",
                  "exchange": "TAIFEX"
                },
                {
                  "product": "MXF",
                  "name": "小型臺指",
                  "contractSize": 50,
                  "currency": "TWD"
                }
              ]
            }
            """;

        var rows = FubonSymbolSpecJsonParser.ParseFutOptProducts(json, FubonQuoteAssetClass.Future);
        Assert.Equal(2, rows.Count);
        Assert.Equal("TXF", rows[0].Product);
        Assert.Equal(200m, rows[0].ContractSize);
        Assert.Equal(1m, rows[0].TickNum);
        Assert.Equal("TWD", rows[0].Currency);
        Assert.Equal("MXF", rows[1].Product);
        Assert.Equal(50m, rows[1].ContractSize);
    }

    [Fact]
    public void REQ_SymbolBrokerSpec_AC02_ParseFutOptTicker_ResolvesContractMonthFromEndDate()
    {
        const string json =
            """
            {
              "symbol": "TXFA7",
              "name": "臺股期貨",
              "product": "TXFA7",
              "endDate": "2027-01-20",
              "exchange": "TAIFEX",
              "contractSize": 200,
              "tickNum": 1
            }
            """;

        var snapshot = FubonSymbolSpecJsonParser.ParseFutOptTicker(json, "TXFA7");
        Assert.NotNull(snapshot);
        Assert.Equal("TXF", snapshot!.Product);
        Assert.Equal("202701", snapshot.ContractMonth);
        Assert.Equal(200m, snapshot.ContractSize);
    }

    [Fact]
    public void REQ_SymbolBrokerSpec_AC03_ParseStockTicker_MapsEquity()
    {
        const string json =
            """
            {
              "symbol": "2330",
              "name": "台積電",
              "exchange": "TWSE",
              "currency": "TWD",
              "tickNum": 5
            }
            """;

        var snapshot = FubonSymbolSpecJsonParser.ParseStockTicker(json, "2330", "TWSE");
        Assert.NotNull(snapshot);
        Assert.Equal(FubonQuoteAssetClass.Stock, snapshot!.AssetClass);
        Assert.Equal("台積電", snapshot.Name);
        Assert.Equal(5m, snapshot.TickNum);
    }
}