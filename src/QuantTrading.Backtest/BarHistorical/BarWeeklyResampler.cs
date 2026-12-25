namespace QuantTrading.Backtest.BarHistorical;

using System.Globalization;
using QuantTrading.Domain;

/// <summary>
/// Aggregates TAIFEX daily bars into ISO calendar weeks (Monday-based) in Taipei local time.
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
        var groups = new List<List<Bar>>();
        List<Bar>? current = null;
        var currentKey = default((int Year, int Week));

        foreach (var bar in ordered)
        {
            var local = UtcNsToTaipeiDate(bar.StartTimestamp.Value);
            var key = (ISOWeek.GetYear(local), ISOWeek.GetWeekOfYear(local));
            if (current is null || key != currentKey)
            {
                current = [bar];
                groups.Add(current);
                currentKey = key;
            }
            else
            {
                current.Add(bar);
            }
        }

        var result = new List<Bar>(groups.Count);
        foreach (var weekBars in groups)
        {
            var first = weekBars[0];
            var last = weekBars[^1];
            result.Add(first with
            {
                BarType = new BarType("1w"),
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

    private static DateOnly UtcNsToTaipeiDate(long utcNs)
    {
        var utc = DateTimeOffset.FromUnixTimeMilliseconds(utcNs / 1_000_000L).UtcDateTime;
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, Taipei);
        return DateOnly.FromDateTime(local);
    }
}