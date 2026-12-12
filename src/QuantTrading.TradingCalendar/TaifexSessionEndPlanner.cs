namespace QuantTrading.TradingCalendar;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public static class TaifexSessionEndPlanner
{
    private static readonly TimeZoneInfo Taipei =
        TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");

    /// <summary>
    /// UTC nanosecond timestamps when day and night sessions end for a calendar date in Taipei.
    /// Night session close may fall on the next calendar day.
    /// </summary>
    public static IReadOnlyList<UtcNanoseconds> GetSessionEndTimes(
        DateOnly sessionCalendarDate,
        ProductSessionSchedule schedule)
    {
        var ends = new List<UtcNanoseconds>();
        ends.Add(ToUtcNs(sessionCalendarDate, schedule.DaySessionClose));

        if (schedule.NightSessionOpen is not null && schedule.NightSessionClose is not null)
        {
            var nightCloseDate = sessionCalendarDate;
            if (schedule.NightSessionClose.Value <= schedule.NightSessionOpen.Value)
            {
                nightCloseDate = sessionCalendarDate.AddDays(1);
            }

            ends.Add(ToUtcNs(nightCloseDate, schedule.NightSessionClose.Value));
        }

        return ends;
    }

    private static UtcNanoseconds ToUtcNs(DateOnly date, TimeOnly time)
    {
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);
        var offset = new DateTimeOffset(local, Taipei.GetUtcOffset(local));
        return new UtcNanoseconds(offset.ToUnixTimeMilliseconds() * 1_000_000L);
    }
}