namespace QuantTrading.Backtest.BarHistorical;

using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public static class BarResampler
{
    public static IReadOnlyList<Bar> Resample(
        IReadOnlyList<Bar> oneMinuteBars,
        int targetMinutes,
        string session = "regular",
        TaifexHolidayCalendar? holidaysForDaily = null)
    {
        if (targetMinutes <= 1)
        {
            return oneMinuteBars;
        }

        var result = new List<Bar>();
        Bar? forming = null;
        long bucketStartNs = 0;
        var barType = new BarType($"{targetMinutes}m");

        foreach (var bar in oneMinuteBars.OrderBy(b => b.StartTimestamp.Value))
        {
            if (!TaipeiBarBucketMath.TryResolveBucketStartNs(
                    bar.StartTimestamp.Value,
                    targetMinutes,
                    session,
                    targetMinutes >= 24 * 60 ? holidaysForDaily : null,
                    out var currentBucket,
                    out var bucketEndNs))
            {
                continue;
            }

            if (forming is null || bucketStartNs != currentBucket)
            {
                if (forming is not null)
                {
                    result.Add(forming with { IsClosed = true });
                }

                bucketStartNs = currentBucket;
                forming = bar with
                {
                    BarType = barType,
                    StartTimestamp = new UtcNanoseconds(bucketStartNs),
                    EndTimestamp = new UtcNanoseconds(bucketEndNs),
                    IsClosed = false,
                };
            }
            else
            {
                forming = forming with
                {
                    High = new Price(Math.Max(forming.High.Value, bar.High.Value)),
                    Low = new Price(Math.Min(forming.Low.Value, bar.Low.Value)),
                    Close = bar.Close,
                    Volume = new Quantity(forming.Volume.Value + bar.Volume.Value),
                };
            }
        }

        if (forming is not null)
        {
            result.Add(forming with { IsClosed = true });
        }

        return result;
    }
}