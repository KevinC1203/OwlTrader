namespace QuantTrading.DataEngine;

using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public static class TaipeiBarBucketMath
{
    private static readonly TimeZoneInfo Taipei = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "Taipei Standard Time" : "Asia/Taipei");

    public static bool TryResolveBucketStartNs(
        long eventNs,
        int intervalMinutes,
        string sessionMode,
        TaifexHolidayCalendar? holidaysForDaily,
        out long bucketStartNs,
        out long bucketEndNs)
    {
        bucketStartNs = 0;
        bucketEndNs = 0;
        var local = UtcNsToTaipei(eventNs);
        var minutesOfDay = local.Hour * 60 + local.Minute;
        if (!MatchesSession(minutesOfDay, sessionMode))
        {
            return false;
        }

        if (intervalMinutes >= 24 * 60)
        {
            if (holidaysForDaily is null)
            {
                throw new InvalidOperationException("Daily bars require a TAIFEX holiday calendar.");
            }

            var tradingDay = TaifexExchangeTradingDay.FromTaipeiLocal(local, holidaysForDaily);
            var dayOpenLocal = tradingDay.ToDateTime(new TimeOnly(8, 45));
            var dayOpenUtc = TimeZoneInfo.ConvertTimeToUtc(
                DateTime.SpecifyKind(dayOpenLocal, DateTimeKind.Unspecified),
                Taipei);
            bucketStartNs = new DateTimeOffset(dayOpenUtc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
            var dayCloseLocal = tradingDay.ToDateTime(new TimeOnly(13, 45));
            var dayCloseUtc = TimeZoneInfo.ConvertTimeToUtc(
                DateTime.SpecifyKind(dayCloseLocal, DateTimeKind.Unspecified),
                Taipei);
            bucketEndNs = new DateTimeOffset(dayCloseUtc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
            return true;
        }

        if (!TryGetSessionAnchor(minutesOfDay, sessionMode, out var anchorMinutes, out var sessionEndMinutes))
        {
            return false;
        }

        var bucketingMinutes = minutesOfDay;
        if (minutesOfDay == sessionEndMinutes)
        {
            bucketingMinutes = sessionEndMinutes - 1;
        }

        var offsetFromAnchor = bucketingMinutes - anchorMinutes;
        if (offsetFromAnchor < 0)
        {
            return false;
        }

        var bucketIndex = offsetFromAnchor / intervalMinutes;
        var bucketStartMinutes = anchorMinutes + bucketIndex * intervalMinutes;
        var bucketStartLocal = LocalFromMinutes(local, bucketStartMinutes);
        var bucketStartUtc = TimeZoneInfo.ConvertTimeToUtc(
            DateTime.SpecifyKind(bucketStartLocal, DateTimeKind.Unspecified),
            Taipei);
        bucketStartNs = new DateTimeOffset(bucketStartUtc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
        bucketEndNs = bucketStartNs + intervalMinutes * BarAggregation.NanosecondsPerMinute;
        return true;
    }

    public static bool MatchesSession(int minutesOfDay, string sessionMode)
    {
        var mode = sessionMode.Trim().ToLowerInvariant();
        var isDay = minutesOfDay is >= 8 * 60 + 45 and <= 13 * 60 + 45;
        var isNight = minutesOfDay is >= 15 * 60 or <= 5 * 60;
        return mode switch
        {
            "all" or "both" => isDay || isNight,
            "regular" => isDay,
            "afterhours" or "after_hours" => isNight,
            _ => true,
        };
    }

    private static bool TryGetSessionAnchor(int minutesOfDay, string sessionMode, out int anchorMinutes, out int sessionEndMinutes)
    {
        anchorMinutes = 0;
        sessionEndMinutes = 0;
        var mode = sessionMode.Trim().ToLowerInvariant();
        var isDay = minutesOfDay is >= 8 * 60 + 45 and <= 13 * 60 + 45;
        var isNight = minutesOfDay is >= 15 * 60 or <= 5 * 60;
        if (mode is "regular" or "day" && isDay)
        {
            anchorMinutes = 8 * 60 + 45;
            sessionEndMinutes = 13 * 60 + 45;
            return true;
        }

        if (mode is "afterhours" or "after_hours" && isNight)
        {
            if (minutesOfDay >= 15 * 60)
            {
                anchorMinutes = 15 * 60;
                sessionEndMinutes = 24 * 60 + 5 * 60;
            }
            else
            {
                anchorMinutes = -9 * 60;
                sessionEndMinutes = 5 * 60;
            }

            return true;
        }

        if (mode is "all" or "both")
        {
            if (isDay)
            {
                anchorMinutes = 8 * 60 + 45;
                sessionEndMinutes = 13 * 60 + 45;
                return true;
            }

            if (isNight)
            {
                if (minutesOfDay >= 15 * 60)
                {
                    anchorMinutes = 15 * 60;
                    sessionEndMinutes = 24 * 60 + 5 * 60;
                }
                else
                {
                    anchorMinutes = -9 * 60;
                    sessionEndMinutes = 5 * 60;
                }

                return true;
            }
        }

        return false;
    }

    private static DateTime LocalFromMinutes(DateTime localContext, int bucketStartMinutes)
    {
        var day = localContext.Date;
        if (bucketStartMinutes < 0)
        {
            bucketStartMinutes += 24 * 60;
            day = day.AddDays(-1);
        }

        return day.AddMinutes(bucketStartMinutes);
    }

    private static DateTime UtcNsToTaipei(long eventNs)
    {
        var utc = DateTimeOffset.FromUnixTimeMilliseconds(eventNs / 1_000_000L).UtcDateTime;
        return TimeZoneInfo.ConvertTimeFromUtc(utc, Taipei);
    }
}