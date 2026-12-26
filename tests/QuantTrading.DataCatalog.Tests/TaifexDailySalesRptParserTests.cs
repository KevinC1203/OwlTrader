using System.Text;
using QuantTrading.DataCatalog.Taifex;

namespace QuantTrading.DataCatalog.Tests;

public sealed class TaifexDailySalesRptParserTests
{
    [Fact]
    public void REQ_SymbolSettings_AC26_RptParser_SkipsSpreadAndHalvesVolume()
    {
        const string text = """
            成交日期,商品代號,到期月份(週別),成交時間,成交價格,成交數量(B+S),近月價格,遠月價格,開盤集合競價
            20251226,TX,202601/202602,084500,21000,4,0,0,N
            20251226,TX,202601,084501,21001,2,0,0,N
            20251226,MTX,202601,150100,18000,10,0,0,N
            """;

        var result = TaifexDailySalesRptParser.ParseText(text, productFilter: null);
        Assert.Equal(1, result.SkippedSpreadRows);
        Assert.Equal(2, result.Rows.Count);
        Assert.Equal(1m, result.Rows[0].ContractVolume);
        Assert.Equal(5m, result.Rows[1].ContractVolume);
        Assert.Equal(new TimeOnly(8, 45, 1), result.Rows[0].TradeTime);
        Assert.Equal(new TimeOnly(15, 1, 0), result.Rows[1].TradeTime);
    }

    [Fact]
    public void REQ_SymbolSettings_AC27_RptParser_Big5Bytes_ParseNightSession()
    {
        TaifexEncoding.EnsureRegistered();
        var encoding = Encoding.GetEncoding(950);
        var line = "20251226,TX,202601,150000,21000,2,0,0,N\n";
        var bytes = encoding.GetBytes("成交日期,商品\n" + line);
        var result = TaifexDailySalesRptParser.ParseBytes(bytes, "TX");
        Assert.Single(result.Rows);
        Assert.Equal(new TimeOnly(15, 0, 0), result.Rows[0].TradeTime);
    }

    [Fact]
    public void REQ_SymbolSettings_AC28_RptParser_ProductFilter()
    {
        const string text = "20251226,TX,202601,084501,21000,2,0,0,N\n20251226,MTX,202601,084502,18000,2,0,0,N\n";
        var txOnly = TaifexDailySalesRptParser.ParseText(text, "TX");
        Assert.Single(txOnly.Rows);
        Assert.Equal("TX", txOnly.Rows[0].ProductCode);
    }
}