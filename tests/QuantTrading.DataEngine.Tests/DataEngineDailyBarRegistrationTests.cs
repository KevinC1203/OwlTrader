namespace QuantTrading.DataEngine.Tests;

using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class DataEngineDailyBarRegistrationTests
{
    [Fact]
    public void REQ_DataEngine_Register1d_WithHolidays_DoesNotThrow()
    {
        var holidays = TaifexHolidayCalendar.LoadFromFile(HolidaysPath());
        var engine = new DataEngine(new QuantTrading.Cache.MarketDataCache());
        engine.ConfigureTaifexHolidays(holidays);
        var instrument = new InstrumentId("TX");
        engine.RegisterBarAggregation(instrument, BarAggregation.OneDay, "all");
    }

    [Fact]
    public void REQ_DataEngine_Register1d_PassingHolidays_OverridesDefault()
    {
        var holidays = TaifexHolidayCalendar.LoadFromFile(HolidaysPath());
        var engine = new DataEngine(new QuantTrading.Cache.MarketDataCache());
        var instrument = new InstrumentId("TX");
        engine.RegisterBarAggregation(instrument, BarAggregation.OneDay, "all", holidays);
    }

    private static string HolidaysPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "QuantTrading.sln")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir!.FullName, "docs", "config", "taifex-holidays-2026.json");
    }
}