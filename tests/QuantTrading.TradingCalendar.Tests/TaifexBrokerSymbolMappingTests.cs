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
}