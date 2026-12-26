namespace QuantTrading.TradingCalendar.Tests;

public sealed class TaifexMarketDataSpecLookupTests
{
    [Theory]
    [InlineData("TXFA7", "TXF", 200, 1, 1)]
    [InlineData("MXFA7", "MXF", 50, 1, 1)]
    [InlineData("TMFA7", "TMF", 10, 1, 1)]
    [InlineData("EXFA7", "EXF", 4000, 100, 5)]
    [InlineData("ZEFA7", "ZEF", 500, 100, 5)]
    [InlineData("FXFA7", "FXF", 1000, 10, 2)]
    [InlineData("ZFFA7", "ZFF", 250, 10, 2)]
    public void REQ_SymbolBrokerSpec_AC18_TaifexLookup_MapsFubonPrefixes(
        string brokerSymbol,
        string expectedPrefix,
        decimal multiplier,
        int priceScaleDenominator,
        int minMovement)
    {
        var lookup = TaifexMarketDataSpecLookup.Load(ResolveInstrumentsPath());
        var prefix = TaifexMarketDataSpecLookup.ExtractFubonProductPrefix(brokerSymbol);
        Assert.Equal(expectedPrefix, prefix);
        var snap = lookup.TryGetForFubonProductPrefix(prefix);
        Assert.NotNull(snap);
        Assert.Equal(multiplier, snap!.Multiplier);
        var (den, min) = BrokerSymbolSpecTaifexSupplement.MapTick(snap.PrimaryTick ?? 1m);
        Assert.Equal(priceScaleDenominator, den);
        Assert.Equal(minMovement, min);
    }

    [Theory]
    [InlineData("TMF")]
    [InlineData("TE")]
    [InlineData("TF")]
    public void REQ_QuoteManager_AC05_TaifexProductCodes_ResolveMarketDataPrefix(string productCode)
    {
        var lookup = TaifexMarketDataSpecLookup.Load(ResolveInstrumentsPath());
        Assert.NotNull(lookup.TryGetMarketDataPrefixForProductCode(productCode));
    }

    [Fact]
    public void REQ_SymbolBrokerSpec_AC19_Supplement_FillsMissingBigPointValueAndTick()
    {
        var lookup = TaifexMarketDataSpecLookup.Load(ResolveInstrumentsPath());
        var patch = new QuantTrading.Abstractions.BrokerSymbolSpecPatch
        {
            AssetClass = "Futures",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            Currency = "TWD",
        };
        var merged = BrokerSymbolSpecTaifexSupplement.Apply(
            patch,
            lookup.TryGetForFubonProductPrefix("MXF"),
            omitDisplayName: false);
        Assert.Equal(50m, merged.BigPointValue);
        Assert.Equal(1, merged.MinMovement);
    }

    private static string ResolveInstrumentsPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "docs", "config", "instruments.taifex.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("instruments.taifex.json not found");
    }
}