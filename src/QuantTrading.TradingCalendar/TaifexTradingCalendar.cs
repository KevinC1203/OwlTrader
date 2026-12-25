namespace QuantTrading.TradingCalendar;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class TaifexTradingCalendar : ITradingCalendar
{
    private static readonly TimeZoneInfo Taipei =
        TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");

    private readonly TaifexHolidayCalendar _holidays;

    public TaifexTradingCalendar(TaifexHolidayCalendar holidays) =>
        _holidays = holidays;

    public bool IsTradingDay(DateOnly calendarDate) => _holidays.IsTradingDay(calendarDate);

    public DateOnly GetTradingDate(UtcNanoseconds utcTime)
    {
        var local = ToTaipei(utcTime);
        var date = DateOnly.FromDateTime(local);
        var time = TimeOnly.FromDateTime(local);

        if (IsInNightSession(time, DefaultSchedule))
        {
            var sessionStartDate = time >= DefaultSchedule.NightSessionOpen!.Value
                ? date
                : date.AddDays(-1);
            return _holidays.GetNextTradingDay(sessionStartDate);
        }

        if (_holidays.IsTradingDay(date))
        {
            return date;
        }

        return _holidays.GetNextTradingDay(date);
    }

    public TradingSessionKind GetSessionKind(UtcNanoseconds utcTime, ProductSessionSchedule schedule)
    {
        var local = ToTaipei(utcTime);
        var time = TimeOnly.FromDateTime(local);
        if (IsInDaySession(time, schedule))
        {
            return TradingSessionKind.Day;
        }

        if (IsInNightSession(time, schedule))
        {
            return TradingSessionKind.Night;
        }

        return TradingSessionKind.Unknown;
    }

    public bool IsContinuousTrading(UtcNanoseconds utcTime, ProductSessionSchedule schedule)
    {
        var kind = GetSessionKind(utcTime, schedule);
        if (kind == TradingSessionKind.Unknown)
        {
            return false;
        }

        var tradingDate = GetTradingDate(utcTime);
        return _holidays.IsTradingDay(tradingDate);
    }

    private static DateTime ToTaipei(UtcNanoseconds utcTime)
    {
        var utc = DateTimeOffset.FromUnixTimeMilliseconds(utcTime.Value / 1_000_000);
        return TimeZoneInfo.ConvertTime(utc, Taipei).DateTime;
    }

    private static bool IsInDaySession(TimeOnly time, ProductSessionSchedule schedule) =>
        time >= schedule.DaySessionOpen && time <= schedule.DaySessionClose;

    private static bool IsInNightSession(TimeOnly time, ProductSessionSchedule schedule)
    {
        if (schedule.NightSessionOpen is null || schedule.NightSessionClose is null)
        {
            return false;
        }

        var open = schedule.NightSessionOpen.Value;
        var close = schedule.NightSessionClose.Value;
        if (open < close)
        {
            return time >= open && time <= close;
        }

        return time >= open || time <= close;
    }

    private static ProductSessionSchedule DefaultSchedule =>
        ProductSessionSchedule.FromTaifexStrings(["08:45", "13:45"], ["15:00", "05:00"]);
}