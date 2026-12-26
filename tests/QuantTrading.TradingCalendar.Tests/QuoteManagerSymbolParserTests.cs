namespace QuantTrading.TradingCalendar.Tests;

using QuantTrading.TradingCalendar;

public class QuoteManagerSymbolParserTests
{
    [Theory]
    [InlineData("ESZ2026", "ES", 2026, 12)]
    [InlineData("ES Z 26", "ES", 2026, 12)]
    [InlineData("TXF H 2026", "TXF", 2026, 8)]
    [InlineData("MXFA7", "MXF", 2027, 1)]
    [InlineData("TXFA7", "TXF", 2027, 1)]
    [InlineData("TX-202701", "TX", 2027, 1)]
    [InlineData("MTX-202701", "MTX", 2027, 1)]
    [InlineData("ESZ26/CME", "ES", 2026, 12)]
    [InlineData("TXF 03 26", "TXF", 2026, 3)]
    [InlineData("@ES", "ES", null, null)]
  public void REQ_QuoteManager_AC01_parses_contract_template(string input, string root, int? year, int? month)
    {
        var r = QuoteManagerSymbolParser.Parse(input, referenceYear: 2026);
        Assert.Equal(root, r.SymbolRoot);
        if (year is null)
        {
            Assert.False(r.IsFuturesContract);
            return;
        }

        Assert.True(r.IsFuturesContract);
        Assert.Equal(year, r.ExpiryYear);
        Assert.Equal(month, r.ExpiryMonth);
    }

    [Theory]
    [InlineData("2330", "2330")]
    [InlineData("TX_CONT", "TX_CONT")]
    public void REQ_QuoteManager_AC02_non_futures_root_equals_name(string input, string root)
    {
        var r = QuoteManagerSymbolParser.Parse(input);
        Assert.Equal(root, r.SymbolRoot);
        Assert.False(r.IsFuturesContract);
    }

    [Theory]
    [InlineData(6, 2026, 2026)]
    [InlineData(7, 2026, 2027)]
    [InlineData(0, 2029, 2030)]
    public void REQ_QuoteManager_AC03_one_digit_year_rolling(int digit, int refYear, int expected)
    {
        Assert.Equal(expected, QuoteManagerSymbolParser.ResolveOneDigitYear(digit, refYear));
    }
}