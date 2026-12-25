namespace QuantTrading.Backtest.BarHistorical;

using QuantTrading.Domain;

/// <summary>
/// Aggregates daily bars into Taipei calendar weeks (Monday through Sunday).
/// Saturday make-up sessions stay in the same week as the preceding Monday–Friday block.
/// </summary>
public static class BarWeeklyResampler
{
    private static readonly TimeZoneInfo Taipei = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "Taipei Standard Time" : "Asia/Taipei");

    public static IReadOnlyList<Bar> Aggregate(IReadOnlyList<Bar> dailyBars)
    {
        if (dailyBars.Count == 0)
        {
            return [];
        }

        var ordered = dailyBars.OrderBy(b => b.StartTimestamp.Value).ToList();
        var groups = new List<(DateOnly WeekStart, List<Bar> Bars)>();
        DateOnly? currentWeekStart = null;
        List<Bar>? current = null;

        foreach (var bar in ordered)
        {
            var local = UtcNsToTaipeiDate(bar.StartTimestamp.Value);
            var weekStart = WeekStartMonday(local);
            if (current is null || weekStart != currentWeekStart)
            {
                current = [bar];
                groups.Add((weekStart, current));
                currentWeekStart = weekStart;
            }
            else
            {
                current!.Add(bar);
            }
        }

        var result = new List<Bar>(groups.Count);
        foreach (var (weekStart, weekBars) in groups)
        {
            var first = weekBars[0];
            var last = weekBars[^1];
            var weekStartNs = TaipeiMidnightNs(weekStart);
            result.Add(first with
            {
                BarType = new BarType("1w"),
                StartTimestamp = weekStartNs,
                High = new Price(weekBars.Max(b => b.High.Value)),
                Low = new Price(weekBars.Min(b => b.Low.Value)),
                Close = last.Close,
                Volume = new Quantity(weekBars.Sum(b => b.Volume.Value)),
                EndTimestamp = last.EndTimestamp,
                IsClosed = weekBars.All(b => b.IsClosed),
            });
        }

        return result;
    }

    internal static DateOnly WeekStartMonday(DateOnly taipeiDate)
    {
        var daysFromMonday = ((int)taipeiDate.DayOfWeek + 6) % 7;
        return taipeiDate.AddDays(-daysFromMonday);
    }

    private static UtcNanoseconds TaipeiMidnightNs(DateOnly day)
    {
        var utc = TimeZoneInfo.ConvertTimeToUtc(
            DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified),
            Taipei);
        return new UtcNanoseconds(new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L);
    }

    private static DateOnly UtcNsToTaipeiDate(long utcNs)
    {
        var utc = DateTimeOffset.FromUnixTimeMilliseconds(utcNs / 1_000_000L).UtcDateTime;
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, Taipei);
        return DateOnly.FromDateTime(local);
    }
}