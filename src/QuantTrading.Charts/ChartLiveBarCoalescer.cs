namespace QuantTrading.Charts;

using QuantTrading.Backtest.BarHistorical;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

internal static class ChartLiveBarCoalescer
{
    public static Bar? SelectLiveBar(
        Bar? minuteBar,
        Bar? dailyBar,
        string interval,
        string session,
        TaifexHolidayCalendar? holidays,
        ref LiveIntervalBucket? bucket)
    {
        if (!ChartBarInterval.TryParse(interval, out var normalized, out var minutes))
        {
            return null;
        }

        if (normalized is "1m")
        {
            return minuteBar;
        }

        if (normalized is "1d")
        {
            return dailyBar;
        }

        if (minuteBar is null)
        {
            return null;
        }

        if (ChartBarInterval.IsWeekly(normalized))
        {
            if (dailyBar is null)
            {
                return null;
            }

            return BarWeeklyResampler.Aggregate([dailyBar]).LastOrDefault();
        }

        if (!TaipeiBarBucketMath.TryResolveBucketStartNs(
                minuteBar.StartTimestamp.Value,
                minutes,
                session,
                minutes >= 24 * 60 ? holidays : null,
                out var bucketStartNs,
                out var bucketEndNs))
        {
            return null;
        }

        if (bucket is null || bucket.BucketStartNs != bucketStartNs)
        {
            bucket = new LiveIntervalBucket(bucketStartNs, bucketEndNs, minuteBar);
            return bucket.Forming;
        }

        bucket.Forming = bucket.Forming with
        {
            High = new Price(Math.Max(bucket.Forming.High.Value, minuteBar.High.Value)),
            Low = new Price(Math.Min(bucket.Forming.Low.Value, minuteBar.Low.Value)),
            Close = minuteBar.Close,
            Volume = new Quantity(bucket.Forming.Volume.Value + minuteBar.Volume.Value),
        };
        return bucket.Forming;
    }

    internal sealed class LiveIntervalBucket
    {
        public LiveIntervalBucket(long bucketStartNs, long bucketEndNs, Bar minuteBar)
        {
            BucketStartNs = bucketStartNs;
            BucketEndNs = bucketEndNs;
            Forming = minuteBar with
            {
                BarType = new BarType(
                    $"{Math.Max(1, (bucketEndNs - bucketStartNs) / BarAggregation.NanosecondsPerMinute)}m"),
                StartTimestamp = new UtcNanoseconds(bucketStartNs),
                EndTimestamp = new UtcNanoseconds(bucketEndNs),
                IsClosed = false,
            };
        }

        public long BucketStartNs { get; }

        public long BucketEndNs { get; }

        public Bar Forming { get; set; }
    }
}