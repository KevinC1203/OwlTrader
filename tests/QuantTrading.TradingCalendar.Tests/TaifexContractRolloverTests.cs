namespace QuantTrading.TradingCalendar.Tests;

public sealed class TaifexContractRolloverTests
{
    [Fact]
    public void REQ006_AC01_last_trading_day_comes_from_instrument_spec_calendar()
    {
        var instruments = GetInstrumentsPath();
        var holidays = TaifexHolidayCalendar.LoadFromFile(GetHolidayPath());
        var rollover = TaifexContractRollover.Load(instruments, holidays);

        var lastDay = rollover.GetLastTradingDay("TX", "202612");
        Assert.Equal(new DateOnly(2026, 12, 16), lastDay);
    }

    [Fact]
    public void REQ006_roll_window_uses_trading_days_before_expiry_from_product_rule()
    {
        var instruments = GetInstrumentsPath();
        var holidays = TaifexHolidayCalendar.LoadFromFile(GetHolidayPath());
        var rollover = TaifexContractRollover.Load(instruments, holidays);

        var rollTrigger = rollover.GetRollTriggerDay("TX", "202612");
        Assert.True(rollTrigger < new DateOnly(2026, 12, 16));
        Assert.False(rollover.ShouldRollOff("TX", "202612", rollTrigger.AddDays(-1)));
        Assert.True(rollover.ShouldRollOff("TX", "202612", rollTrigger));
    }

    [Fact]
    public void REQ006_selects_next_expiry_after_roll_off_day()
    {
        var instruments = GetInstrumentsPath();
        var holidays = TaifexHolidayCalendar.LoadFromFile(GetHolidayPath());
        var rollover = TaifexContractRollover.Load(instruments, holidays);
        var tradingDay = new DateOnly(2026, 12, 1);

        var front = rollover.SelectFrontMonthExpiry("TX", tradingDay);
        Assert.Equal("202612", front);
    }

    private static string GetInstrumentsPath() =>
        Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "docs", "config", "instruments.taifex.json"));

    private static string GetHolidayPath() =>
        Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "docs", "config", "taifex-holidays-2026.json"));
}