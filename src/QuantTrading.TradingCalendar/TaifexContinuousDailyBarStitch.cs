namespace QuantTrading.TradingCalendar;

using QuantTrading.Domain;

/// <summary>
/// Daily (1d) continuous futures stitching when vendor daily bars are stamped at 00:00 Taipei.
/// Assignment and back-adjustment use exchange trading dates vs contract rollover trading days,
/// not intraday UTC stitch handoffs.
/// </summary>
public static class TaifexContinuousDailyBarStitch
{
    public static DateOnly TradingDayFromBar(Bar bar)
    {
        var local = TaifexExchangeTradingDay.ToTaipei(bar.StartTimestamp);
        return DateOnly.FromDateTime(local.Date);
    }

    public static List<Bar> SliceToSegment(
        IReadOnlyList<Bar> bars,
        ContinuousContractSegment segment,
        DateOnly previousRolloverTradingDay,
        string continuousSymbol)
    {
        return bars
            .Where(b =>
            {
                var day = TradingDayFromBar(b);
                return day > previousRolloverTradingDay && day <= segment.RolloverTradingDay;
            })
            .Select(b => b with
            {
                InstrumentId = new InstrumentId(continuousSymbol),
                Source = $"{b.Source}|stitched:{segment.ExpiryYyyyMm}",
            })
            .ToList();
    }

    public static List<Bar> ApplyBackAdjustment(
        IReadOnlyList<Bar> chronological,
        IReadOnlyList<ContinuousContractSegment> segments,
        ContinuousBackAdjustmentMode mode)
    {
        if (mode == ContinuousBackAdjustmentMode.None || segments.Count <= 1 || chronological.Count == 0)
        {
            return chronological.ToList();
        }

        var result = chronological.OrderBy(b => TradingDayFromBar(b)).ThenBy(b => b.StartTimestamp.Value).ToList();

        for (var s = segments.Count - 1; s >= 1; s--)
        {
            var cutoffDay = segments[s - 1].RolloverTradingDay;
            var oldExpiry = segments[s - 1].ExpiryYyyyMm;
            var newExpiry = segments[s].ExpiryYyyyMm;
            var oldBar = result.LastOrDefault(b =>
                TradingDayFromBar(b) == cutoffDay && b.Source.Contains(oldExpiry, StringComparison.Ordinal));
            if (oldBar is null)
            {
                oldBar = result.LastOrDefault(b =>
                    TradingDayFromBar(b) <= cutoffDay && b.Source.Contains(oldExpiry, StringComparison.Ordinal));
            }

            var newBar = result.FirstOrDefault(b =>
                TradingDayFromBar(b) > cutoffDay && b.Source.Contains(newExpiry, StringComparison.Ordinal));
            if (oldBar is null || newBar is null)
            {
                continue;
            }

            var oldClose = oldBar.Close.Value;
            var newOpen = newBar.Open.Value;
            if (oldClose == 0m || newOpen == 0m)
            {
                continue;
            }

            if (mode == ContinuousBackAdjustmentMode.Difference)
            {
                var delta = newOpen - oldClose;
                for (var j = 0; j < result.Count; j++)
                {
                    if (TradingDayFromBar(result[j]) <= cutoffDay)
                    {
                        result[j] = ShiftBar(result[j], delta, 1m);
                    }
                }
            }
            else if (mode == ContinuousBackAdjustmentMode.Ratio)
            {
                var ratio = newOpen / oldClose;
                for (var j = 0; j < result.Count; j++)
                {
                    if (TradingDayFromBar(result[j]) <= cutoffDay)
                    {
                        result[j] = ShiftBar(result[j], 0m, ratio);
                    }
                }
            }
        }

        return result;
    }

    private static Bar ShiftBar(Bar bar, decimal diff, decimal ratio)
    {
        static Price P(decimal v) => new(v);
        decimal Map(decimal price) => price * ratio + diff;
        return bar with
        {
            Open = P(Map(bar.Open.Value)),
            High = P(Map(bar.High.Value)),
            Low = P(Map(bar.Low.Value)),
            Close = P(Map(bar.Close.Value)),
        };
    }
}