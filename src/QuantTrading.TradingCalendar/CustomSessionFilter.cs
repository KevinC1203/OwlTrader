namespace QuantTrading.TradingCalendar;

using QuantTrading.Domain;
using Bar = QuantTrading.Domain.Bar;

public static class CustomSessionFilter
{
    public static bool IsWithinAnySession(
        DateTimeOffset utcInstant,
        IReadOnlyList<TradingSessionRule> sessions,
        string? sessionTimeZoneId)
    {
        if (sessions.Count == 0)
        {
            return true;
        }

        var tz = ResolveTimeZone(sessionTimeZoneId);
        var local = TimeZoneInfo.ConvertTime(utcInstant, tz);
        foreach (var rule in sessions)
        {
            if (IsWithinSession(local, rule))
            {
                return true;
            }
        }

        return false;
    }

    public static DateOnly GetTradingDate(
        DateTimeOffset utcInstant,
        IReadOnlyList<TradingSessionRule> sessions,
        string? sessionTimeZoneId,
        TaifexHolidayCalendar? holidays)
    {
        var tz = ResolveTimeZone(sessionTimeZoneId);
        var local = TimeZoneInfo.ConvertTime(utcInstant, tz);
        if (sessions.Count == 0)
        {
            var date = DateOnly.FromDateTime(local.DateTime);
            return holidays is null || holidays.IsTradingDay(date)
                ? date
                : holidays.GetNextTradingDay(date.AddDays(-1));
        }

        foreach (var rule in sessions)
        {
            if (!IsWithinSession(local, rule))
            {
                continue;
            }

            var sessionStartDate = ResolveSessionOpenDate(local, rule);
            if (rule.SessionEnd)
            {
                return sessionStartDate;
            }

            return sessionStartDate;
        }

        var fallback = DateOnly.FromDateTime(local.DateTime);
        return holidays is not null && !holidays.IsTradingDay(fallback)
            ? holidays.GetNextTradingDay(fallback.AddDays(-1))
            : fallback;
    }

    public static IReadOnlyList<Bar> FilterBars(
        IReadOnlyList<Bar> bars,
        IReadOnlyList<TradingSessionRule> sessions,
        string? sessionTimeZoneId)
    {
        if (sessions.Count == 0)
        {
            return bars;
        }

        return bars
            .Where(b =>
            {
                var utc = DateTimeOffset.FromUnixTimeSeconds(b.StartTimestamp.Value / 1_000_000_000L);
                return IsWithinAnySession(utc, sessions, sessionTimeZoneId);
            })
            .ToList();
    }

    private static bool IsWithinSession(DateTimeOffset local, TradingSessionRule rule)
    {
        var time = TimeOnly.FromDateTime(local.DateTime);
        if (rule.OpenDay == rule.CloseDay && rule.CloseTime > rule.OpenTime)
        {
            return time >= rule.OpenTime && time <= rule.CloseTime;
        }

        if (rule.CloseTime <= rule.OpenTime || rule.CloseDay != rule.OpenDay)
        {
            return time >= rule.OpenTime || time <= rule.CloseTime;
        }

        var openAt = ComposeLocal(rule.OpenDay, rule.OpenTime, local);
        var closeAt = ComposeLocal(rule.CloseDay, rule.CloseTime, local);
        if (closeAt <= openAt)
        {
            closeAt = closeAt.AddDays(7);
        }

        if (local >= openAt && local <= closeAt)
        {
            return true;
        }

        var prevOpen = openAt.AddDays(-7);
        var prevClose = closeAt.AddDays(-7);
        return local >= prevOpen && local <= prevClose;
    }

    private static DateOnly ResolveSessionOpenDate(DateTimeOffset local, TradingSessionRule rule)
    {
        if (rule.OpenDay == rule.CloseDay && rule.CloseTime > rule.OpenTime)
        {
            return DateOnly.FromDateTime(local.DateTime);
        }

        var time = TimeOnly.FromDateTime(local.DateTime);
        if (rule.CloseTime <= rule.OpenTime || rule.CloseDay != rule.OpenDay)
        {
            return time <= rule.CloseTime
                ? DateOnly.FromDateTime(local.DateTime).AddDays(-1)
                : DateOnly.FromDateTime(local.DateTime);
        }

        var openAt = ComposeLocal(rule.OpenDay, rule.OpenTime, local);
        if (local < openAt)
        {
            openAt = openAt.AddDays(-7);
        }

        return DateOnly.FromDateTime(openAt.DateTime);
    }

    private static DateTimeOffset ComposeLocal(DayOfWeek day, TimeOnly time, DateTimeOffset referenceLocal)
    {
        var date = DateOnly.FromDateTime(referenceLocal.DateTime);
        var delta = ((int)day - (int)date.DayOfWeek + 7) % 7;
        var dayDate = date.AddDays(delta);
        var dt = dayDate.ToDateTime(time);
        return new DateTimeOffset(dt, referenceLocal.Offset);
    }

    private static TimeZoneInfo ResolveTimeZone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || string.Equals(id, "Exchange", StringComparison.OrdinalIgnoreCase))
        {
            id = OperatingSystem.IsWindows() ? "Taipei Standard Time" : "Asia/Taipei";
        }

        return TimeZoneInfo.FindSystemTimeZoneById(id);
    }
}