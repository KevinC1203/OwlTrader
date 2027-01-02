using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

namespace QuantTrading.TradingCalendar.Tests;

public sealed class TaifexBrokerSymbolMappingTests
{
    private static readonly string InstrumentsPath = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "config", "instruments.taifex.json"));

    [Fact]
    public void REQ002_M3_MapsFitxReportSymbolToTxInstrument()
    {
        var specs = TaifexInstrumentSpecificationSource.LoadFromFile(InstrumentsPath);
        var mapped = specs.TryMapBrokerReportSymbol("FITX", "202612");
        Assert.NotNull(mapped);
        Assert.Equal("TX-202612", mapped!.Value.Value);
    }

    [Fact]
    public void REQ014_AC04_CalendarSpread_ResolvesToTaifexSpreadMarketDataSymbol_NeverBarePrefix()
    {
        var specs = TaifexInstrumentSpecificationSource.LoadFromFile(InstrumentsPath);

        var txJanFeb = specs.TryGetBrokerMarketDataSymbol(new InstrumentId("TX-202701/202702"));
        var txJanMar = specs.TryGetBrokerMarketDataSymbol(new InstrumentId("TX-202701/202703"));
        var txfJanFeb = specs.TryGetBrokerMarketDataSymbol(new InstrumentId("TXF202701/202702"));
        var txYearRoll = specs.TryGetBrokerMarketDataSymbol(new InstrumentId("TX-202612/202701"));

        Assert.Equal("TXFA7/B7", txJanFeb);
        Assert.Equal("TXFA7/C7", txJanMar);
        Assert.Equal("TXFA7/B7", txfJanFeb);
        Assert.Equal("TXFL6/A7", txYearRoll);
        Assert.NotEqual("TXF", txJanFeb);
        Assert.NotEqual(txJanFeb, txJanMar);
    }

    [Fact]
    public void REQ014_AC05_TaifexMarketDataSpecLookup_ResolvesPerProductMultiplierForSpreads()
    {
        var lookup = TaifexMarketDataSpecLookup.Load(InstrumentsPath);

        Assert.Equal(200m, lookup.TryGetMultiplierForInstrument(new InstrumentId("TX-202701/202702")));
        Assert.Equal(200m, lookup.TryGetMultiplierForInstrument(new InstrumentId("TXF202701/202702")));
        Assert.Equal(50m, lookup.TryGetMultiplierForInstrument(new InstrumentId("MX-202701/202702")));
        Assert.Equal(50m, lookup.TryGetMultiplierForInstrument(new InstrumentId("MTX-202701/202702")));
        Assert.Equal(50m, lookup.TryGetMultiplierForInstrument(new InstrumentId("MXF202701/202702")));
        Assert.Equal(10m, lookup.TryGetMultiplierForInstrument(new InstrumentId("TMX-202701/202702")));
        Assert.Equal(10m, lookup.TryGetMultiplierForInstrument(new InstrumentId("TMF-202701/202702")));
        Assert.Null(lookup.TryGetMultiplierForInstrument(new InstrumentId("ZZZ-202701/202702")));
    }
}