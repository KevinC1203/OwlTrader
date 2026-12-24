namespace QuantTrading.Backtest.BarHistorical;

using QuantTrading.DataEngine;
using QuantTrading.Domain;

public static class BarResampler
{
    public static IReadOnlyList<Bar> Resample(IReadOnlyList<Bar> oneMinuteBars, int targetMinutes)
    {
        if (targetMinutes <= 1)
        {
            return oneMinuteBars;
        }

        var bucketNs = targetMinutes * BarAggregation.NanosecondsPerMinute;
        var result = new List<Bar>();
        Bar? forming = null;
        long bucketStart = 0;

        foreach (var bar in oneMinuteBars.OrderBy(b => b.StartTimestamp.Value))
        {
            var start = bar.StartTimestamp.Value;
            var currentBucket = start / bucketNs * bucketNs;
            if (forming is null || bucketStart != currentBucket)
            {
                if (forming is not null)
                {
                    result.Add(forming with { IsClosed = true });
                }

                bucketStart = currentBucket;
                forming = bar with
                {
                    BarType = new BarType($"{targetMinutes}m"),
                    StartTimestamp = new UtcNanoseconds(bucketStart),
                    EndTimestamp = new UtcNanoseconds(bucketStart + bucketNs),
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