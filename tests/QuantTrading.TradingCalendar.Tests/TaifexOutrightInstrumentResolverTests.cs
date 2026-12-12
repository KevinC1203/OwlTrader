namespace QuantTrading.TradingCalendar.Tests;

using QuantTrading.Domain;

public sealed class TaifexOutrightInstrumentResolverTests
{
    [Fact]
    public void REQ006_continuous_TX_maps_to_front_month_outright()
    {
        var instruments = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "docs", "config", "instruments.taifex.json"));
        var holidays = TaifexHolidayCalendar.LoadFromFile(Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "docs", "config", "taifex-holidays-2026.json")));
        var rollover = TaifexContractRollover.Load(instruments, holidays);
        var resolver = new TaifexOutrightInstrumentResolver(rollover);

        var outright = resolver.ResolveOutright(new InstrumentId("TX"), new DateOnly(2026, 12, 1));
        Assert.Equal("TX-202612", outright.Value);
    }
}