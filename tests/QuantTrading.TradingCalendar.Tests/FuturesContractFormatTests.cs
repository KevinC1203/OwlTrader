namespace QuantTrading.TradingCalendar.Tests;

using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class FuturesContractFormatTests
{
    private static SymbolDictionaryEntry TxfRoot() =>
        new()
        {
            SymbolRoot = "TXF",
            Exchange = "TAIFEX",
            BigPointValue = 200,
            ContractCodePrefix = "TXF",
            MonthCodeScheme = FuturesMonthCodeScheme.TaifexAToL,
            YearFormat = FuturesYearFormat.OneDigit,
        };

    private static SymbolDictionaryEntry EsRoot() =>
        new()
        {
            SymbolRoot = "ES",
            Exchange = "CME",
            Currency = "USD",
            BigPointValue = 50,
            MonthCodeScheme = FuturesMonthCodeScheme.CmeFToZ,
            YearFormat = FuturesYearFormat.Auto,
        };

    private static SymbolDictionaryEntry TxRoot() =>
        new()
        {
            SymbolRoot = "TX",
            Exchange = "TAIFEX",
            BigPointValue = 200,
            MonthCodeScheme = FuturesMonthCodeScheme.TaifexAToL,
            YearFormat = FuturesYearFormat.FourDigit,
        };

    [Fact]
    public void REQ_SymbolDictionary_AC02_txf_root_disambiguates_F_as_june_not_cme_january()
    {
        var txf = TxfRoot();
        var parsed = QuoteManagerSymbolParser.ParseForDictionary("TXFF7", txf, referenceYear: 2026);
        Assert.Equal(2027, parsed.ExpiryYear);
        Assert.Equal(6, parsed.ExpiryMonth);
    }

    [Fact]
    public void REQ_SymbolDictionary_AC03_es_root_parses_F_as_cme_january()
    {
        var es = EsRoot();
        var fromSeven = QuoteManagerSymbolParser.ParseForDictionary("ESF7", es, referenceYear: 2026);
        Assert.Equal(2027, fromSeven.ExpiryYear);
        Assert.Equal(1, fromSeven.ExpiryMonth);
        var from27 = QuoteManagerSymbolParser.ParseForDictionary("ESF27", es, referenceYear: 2026);
        Assert.Equal(2027, from27.ExpiryYear);
        Assert.Equal(1, from27.ExpiryMonth);
        var from2027 = QuoteManagerSymbolParser.ParseForDictionary("ESF2027", es, referenceYear: 2026);
        Assert.Equal(2027, from2027.ExpiryYear);
        Assert.Equal(1, from2027.ExpiryMonth);
    }

    [Theory]
    [InlineData("MXFA7", 2027, 1)]
    [InlineData("TXFL6", 2026, 12)]
    [InlineData("TXFC7", 2027, 3)]
    public void REQ_SymbolDictionary_AC04_taifex_broker_codes(string code, int year, int month)
    {
        var root = code.StartsWith("MXF", StringComparison.Ordinal) ? "MXF" : "TXF";
        var dict = root == "MXF"
            ? TxfRoot() with { SymbolRoot = "MXF", ContractCodePrefix = "MXF" }
            : TxfRoot();
        var parsed = QuoteManagerSymbolParser.ParseForDictionary(code, dict, referenceYear: 2026);
        Assert.Equal(year, parsed.ExpiryYear);
        Assert.Equal(month, parsed.ExpiryMonth);
    }

    [Fact]
    public void REQ_SymbolDictionary_AC05_year_first_canonical_yyyymm()
    {
        var tx = TxRoot();
        var parsed = QuoteManagerSymbolParser.ParseForDictionary("TX-202701", tx, referenceYear: 2026);
        Assert.Equal(2027, parsed.ExpiryYear);
        Assert.Equal(1, parsed.ExpiryMonth);
    }
}