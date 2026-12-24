namespace QuantTrading.TradingCalendar;

using QuantTrading.Domain;

/// <summary>TAIFEX trading-date assignment (night session at 15:00+ Taipei belongs to the next exchange trading day).</summary>
public static class TaifexExchangeTradingDay
{
    private static readonly TimeZoneInfo Taipei = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "Taipei Standard Time" : "Asia/Taipei");

    public static DateOnly FromUtcNanoseconds(UtcNanoseconds utcTime, TaifexHolidayCalendar holidays) =>
        new TaifexTradingCalendar(holidays).GetTradingDate(utcTime);

    public static DateOnly FromTaipeiLocal(DateTime taipeiUnspecified, TaifexHolidayCalendar holidays)
    {
        var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(taipeiUnspecified, DateTimeKind.Unspecified), Taipei);
        var ns = new UtcNanoseconds(new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L);
        return FromUtcNanoseconds(ns, holidays);
    }

    public static DateTime ToTaipei(UtcNanoseconds utcTime)
    {
        var utc = DateTimeOffset.FromUnixTimeMilliseconds(utcTime.Value / 1_000_000L).UtcDateTime;
        return TimeZoneInfo.ConvertTimeFromUtc(utc, Taipei);
    }
}