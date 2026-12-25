namespace QuantTrading.TradingCalendar;

using QuantTrading.Domain;

/// <summary>
/// TAIFEX continuous futures stitch boundaries (distinct from live <see cref="SymbolContinuousContractResolver.ResolveActiveContract"/> rollover at 13:30).
/// </summary>
public static class TaifexContinuousRolloverHandoff
{
    public static UtcNanoseconds ComputeStitchHandoffUtc(
        DateOnly outgoingRolloverTradingDay,
        SymbolDefinition symbol,
        string sessionMode,
        TaifexHolidayCalendar holidays)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        ArgumentNullException.ThrowIfNull(holidays);

        var tz = ResolveTimeZone(symbol.SessionTimeZone);
        var mode = sessionMode.Trim().ToLowerInvariant();

        if (mode is "regular" or "day")
        {
            var nextTradingDay = holidays.GetNextTradingDay(outgoingRolloverTradingDay);
            var dayOpen = ResolveDaySessionOpen(symbol.Sessions);
            return TaipeiLocalToUtc(nextTradingDay, dayOpen, tz);
        }

        // Full session and night session: new contract begins at night open on the rollover trading day.
        if (mode is "all" or "both" or "afterhours" or "after_hours")
        {
            var nightOpen = ResolveNightSessionOpen(symbol.Sessions);
            return TaipeiLocalToUtc(outgoingRolloverTradingDay, nightOpen, tz);
        }

        var fallbackOpen = ResolveDaySessionOpen(symbol.Sessions);
        var fallbackDay = holidays.GetNextTradingDay(outgoingRolloverTradingDay);
        return TaipeiLocalToUtc(fallbackDay, fallbackOpen, tz);
    }

    internal static TimeOnly ResolveDaySessionOpen(IReadOnlyList<TradingSessionRule> sessions)
    {
        foreach (var rule in sessions)
        {
            if (rule.SessionEnd || string.Equals(rule.Label, "日盤", StringComparison.Ordinal))
            {
                return rule.OpenTime;
            }
        }

        return sessions.Count > 0 ? sessions[0].OpenTime : new TimeOnly(8, 45);
    }

    internal static TimeOnly ResolveNightSessionOpen(IReadOnlyList<TradingSessionRule> sessions)
    {
        foreach (var rule in sessions)
        {
            if (!rule.SessionEnd)
            {
                return rule.OpenTime;
            }
        }

        return new TimeOnly(15, 0);
    }

    private static TimeZoneInfo ResolveTimeZone(string? sessionTimeZoneId)
    {
        var id = string.IsNullOrWhiteSpace(sessionTimeZoneId) || sessionTimeZoneId == "Exchange"
            ? "Asia/Taipei"
            : sessionTimeZoneId;
        return TimeZoneInfo.FindSystemTimeZoneById(id);
    }

    private static UtcNanoseconds TaipeiLocalToUtc(DateOnly day, TimeOnly time, TimeZoneInfo tz)
    {
        var local = day.ToDateTime(time);
        var offset = tz.GetUtcOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified));
        var utc = new DateTimeOffset(local, offset).ToUniversalTime();
        return new UtcNanoseconds(utc.ToUnixTimeMilliseconds() * 1_000_000L);
    }
}