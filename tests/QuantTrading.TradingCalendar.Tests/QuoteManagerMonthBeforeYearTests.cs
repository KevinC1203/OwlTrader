namespace QuantTrading.TradingCalendar.Tests;

using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class QuoteManagerMonthBeforeYearTests
{
    private static SymbolDictionaryEntry EsRoot() =>
        new()
        {
            SymbolRoot = "ES",
            Exchange = "CME",
            BigPointValue = 50,
            MonthCodeScheme = FuturesMonthCodeScheme.CmeFToZ,
            YearFormat = FuturesYearFormat.Auto,
        };

    private static SymbolDictionaryEntry TxfRoot() =>
        new()
        {
            SymbolRoot = "TXF",
            Exchange = "TAIFEX",
            BigPointValue = 200,
            MonthCodeScheme = FuturesMonthCodeScheme.TaifexAToL,
            YearFormat = FuturesYearFormat.OneDigit,
        };

  [Theory]
    [InlineData("ESF2027", 2027, 1)]
    [InlineData("ESF27", 2027, 1)]
    [InlineData("ESF7", 2027, 1)]
    [InlineData("ES_F2027", 2027, 1)]
    [InlineData("ES-F-27", 2027, 1)]
    [InlineData("TXFA7", 2027, 1)]
    [InlineData("TXF_A7", 2027, 1)]
    [InlineData("TXF-C27", 2027, 3)]
    [InlineData("TXF-A-2027", 2027, 1)]
    public void REQ_MonthBeforeYear_AC01_letter_month_codes(string code, int year, int month)
    {
        var dict = code.StartsWith("ES", StringComparison.Ordinal) ? EsRoot() : TxfRoot();
        var parsed = QuoteManagerSymbolParser.ParseForDictionary(code, dict, referenceYear: 2026);
        Assert.True(parsed.IsFuturesContract);
        Assert.Equal(year, parsed.ExpiryYear);
        Assert.Equal(month, parsed.ExpiryMonth);
    }

    [Theory]
    [InlineData("MTX-202701")]
    [InlineData("TX-202701")]
    [InlineData("MTX_202701")]
    [InlineData("MTX202701")]
    public void REQ_MonthBeforeYear_AC02_year_first_yyyymm_unchanged(string code)
    {
        var tx = new SymbolDictionaryEntry
        {
            SymbolRoot = "TX",
            Exchange = "TAIFEX",
            MonthCodeScheme = FuturesMonthCodeScheme.TaifexAToL,
            YearFormat = FuturesYearFormat.FourDigit,
        };
        var parsed = code.StartsWith("MTX", StringComparison.Ordinal)
            ? QuoteManagerSymbolParser.ParseForDictionary(code, tx with { SymbolRoot = "MTX" }, 2026)
            : QuoteManagerSymbolParser.ParseForDictionary(code, tx, 2026);
        Assert.True(parsed.IsFuturesContract);
        Assert.Equal(2027, parsed.ExpiryYear);
        Assert.Equal(1, parsed.ExpiryMonth);
    }

    [Theory]
    [InlineData("TX12027")]
    [InlineData("TX012027")]
    [InlineData("TX127")]
    [InlineData("TX 1 2027")]
    [InlineData("TX 03 27")]
    public void REQ_MonthBeforeYear_AC03_rejects_numeric_month_before_year(string code)
    {
        var tx = new SymbolDictionaryEntry
        {
            SymbolRoot = "TX",
            Exchange = "TAIFEX",
            MonthCodeScheme = FuturesMonthCodeScheme.TaifexAToL,
            YearFormat = FuturesYearFormat.FourDigit,
        };
        var parsed = QuoteManagerSymbolParser.ParseForDictionary(code, tx, referenceYear: 2026);
        Assert.False(parsed.IsFuturesContract);
    }

    [Theory]
    [InlineData("2330")]
    [InlineData("0050")]
    public void REQ_MonthBeforeYear_AC04_all_digit_stocks_unchanged(string code)
    {
        var parsed = QuoteManagerSymbolParser.Parse(code);
        Assert.Equal(code, parsed.SymbolRoot);
        Assert.False(parsed.IsFuturesContract);
    }
}