using QuantTrading.Abstractions;

namespace QuantTrading.TradingCalendar.Tests;

public sealed class SymbolSearchMatcherTests
{
    [Theory]
    [InlineData("臺指", "TX_CONT", "台指連續月")]
    [InlineData("台指", "TX_CONT", "台指連續月")]
    [InlineData("小台", "MXFA7", "小型臺指")]
    [InlineData("小臺", "MXFA7", "小型臺指")]
    [InlineData("微台", "TMFA7", "微型臺指")]
    [InlineData("電子期", "EXFA7", "電子期貨")]
    [InlineData("金融期", "FXFA7", "金融期貨")]
    [InlineData("TXF", "TXFA7", "臺股期貨", "TXF")]
    public void REQ_SymbolBrokerSpec_AC16_MatchesAliasesAndOrthography(
        string query,
        string symbol,
        string displayName,
        string? product = null)
    {
        Assert.True(SymbolSearchMatcher.Matches(query, symbol, displayName, product));
    }

    [Theory]
    [InlineData("MTX", "MXFA7", "小型臺指", "MXF")]
    [InlineData("TX", "TXFA6", "臺股期貨", "TXF")]
    public void REQ_SymbolSettings_AC40_TaifexFubonProductCodes_MatchImportedContracts(
        string query,
        string symbol,
        string displayName,
        string product)
    {
        Assert.True(SymbolSearchMatcher.Matches(query, symbol, displayName, product));
    }

    [Fact]
    public void REQ_SymbolBrokerSpec_AC17_TaifexOrthography_NormalizesTaiwanVariants()
    {
        Assert.Equal("臺指", SymbolSearchMatcher.NormalizeTaiwanOrthography("台指"));
    }

    [Fact]
    public void REQ_SymbolBrokerSpec_AC22_TsmcChineseName_ExactDisplayNameRanksAbovePartial()
    {
        var query = "台積電";
        var stockScore = SymbolSearchMatcher.ComputeMatchScore(query, "2330", "台積電");
        var futureScore = SymbolSearchMatcher.ComputeMatchScore(query, "CDFA7", "台積電期貨017");
        Assert.True(stockScore > futureScore);
    }
}