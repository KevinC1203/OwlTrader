namespace QuantTrading.TradingCalendar;

using QuantTrading.Domain;

public readonly record struct CustomFuturesDailyMetrics(decimal Volume, decimal OpenInterest);

public static class CustomFuturesRolloverEngine
{
    public static DateOnly ResolveTimeRolloverTradingDay(
        DateOnly lastTradingDay,
        ContinuousFuturesConfig config,
        TaifexHolidayCalendar holidays)
    {
        if (config.TradingDaysPriorToExpiration is < 0 or > 99)
        {
            throw new InvalidOperationException("TradingDaysPriorToExpiration must be 0–99.");
        }

        if (config.OffsetMonthsPrior is < 0 or > 9)
        {
            throw new InvalidOperationException("OffsetMonthsPrior must be 0–9.");
        }

        var anchor = lastTradingDay;
        if (config.OffsetMonthsPrior > 0)
        {
            anchor = anchor.AddMonths(-config.OffsetMonthsPrior);
        }

        return config.TradingDaysPriorToExpiration == 0
            ? anchor
            : holidays.AddTradingDays(anchor, -config.TradingDaysPriorToExpiration);
    }

    public static bool EventRolloverTriggered(
        IReadOnlyList<CustomFuturesDailyMetrics> currentTail,
        IReadOnlyList<CustomFuturesDailyMetrics> nextTail,
        ContinuousFuturesConfig config)
    {
        if (config.DaysOfHigher is < 1 or > 9)
        {
            throw new InvalidOperationException("DaysOfHigher must be 1–9.");
        }

        if (currentTail.Count < config.DaysOfHigher || nextTail.Count < config.DaysOfHigher)
        {
            return false;
        }

        for (var i = 0; i < config.DaysOfHigher; i++)
        {
            var idx = currentTail.Count - config.DaysOfHigher + i;
            var current = currentTail[idx];
            var next = nextTail[idx];
            if (!IsHigher(next, current, config.EventMetric))
            {
                return false;
            }
        }

        return true;
    }

    public static DateOnly ResolveEventRolloverTradingDay(
        DateOnly lastTradingDay,
        DateOnly timeFallbackRollover,
        IReadOnlyList<DatedCustomFuturesDailyMetrics> currentMetrics,
        IReadOnlyList<DatedCustomFuturesDailyMetrics> nextMetrics,
        ContinuousFuturesConfig config,
        TaifexHolidayCalendar holidays)
    {
        var upper = timeFallbackRollover;
        if (upper > lastTradingDay)
        {
            upper = lastTradingDay;
        }

        var day = upper;
        for (var guard = 0; guard < 400; guard++)
        {
            if (!TryExtractMetricTail(currentMetrics, day, config.DaysOfHigher, holidays, out var currentTail)
                || !TryExtractMetricTail(nextMetrics, day, config.DaysOfHigher, holidays, out var nextTail))
            {
                day = holidays.AddTradingDays(day, -1);
                if (day < upper.AddMonths(-18))
                {
                    break;
                }

                continue;
            }

            if (EventRolloverTriggered(currentTail, nextTail, config))
            {
                return day;
            }

            if (day <= upper.AddMonths(-18))
            {
                break;
            }

            day = holidays.AddTradingDays(day, -1);
        }

        return timeFallbackRollover;
    }

    private static bool TryExtractMetricTail(
        IReadOnlyList<DatedCustomFuturesDailyMetrics> series,
        DateOnly endDay,
        int days,
        TaifexHolidayCalendar holidays,
        out IReadOnlyList<CustomFuturesDailyMetrics> tail)
    {
        var byDay = series.ToDictionary(x => x.TradingDay, x => x.Metrics);
        var collected = new List<CustomFuturesDailyMetrics>(days);
        var day = endDay;
        for (var i = 0; i < days; i++)
        {
            if (!byDay.TryGetValue(day, out var metrics))
            {
                tail = [];
                return false;
            }

            collected.Insert(0, metrics);
            day = holidays.AddTradingDays(day, -1);
        }

        tail = collected;
        return true;
    }

    public static IReadOnlyList<CustomFuturesUnderlyingContract> ApplyContractRank(
        IReadOnlyList<CustomFuturesUnderlyingContract> orderedByExpiry,
        int contractRankNearest)
    {
        if (contractRankNearest < 1)
        {
            throw new InvalidOperationException("ContractRankNearest must be >= 1.");
        }

        var index = contractRankNearest - 1;
        if (index < 0 || index >= orderedByExpiry.Count)
        {
            return [];
        }

        return [orderedByExpiry[index]];
    }

    private static bool IsHigher(
        CustomFuturesDailyMetrics next,
        CustomFuturesDailyMetrics current,
        CustomFuturesEventMetric metric) =>
        metric switch
        {
            CustomFuturesEventMetric.Volume => next.Volume > current.Volume,
            CustomFuturesEventMetric.OpenInterest => next.OpenInterest > current.OpenInterest,
            CustomFuturesEventMetric.OpenInterestOrVolume =>
                next.OpenInterest > current.OpenInterest || next.Volume > current.Volume,
            CustomFuturesEventMetric.OpenInterestAndVolume =>
                next.OpenInterest > current.OpenInterest && next.Volume > current.Volume,
            _ => false,
        };
}