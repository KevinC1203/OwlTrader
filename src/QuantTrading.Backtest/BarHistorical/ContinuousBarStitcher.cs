namespace QuantTrading.Backtest.BarHistorical;

using QuantTrading.Abstractions;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class ContinuousBarStitcher
{
    private readonly SymbolContinuousContractResolver _resolver;

    public ContinuousBarStitcher(
        IDataCatalog catalog,
        SymbolContinuousContractResolver resolver,
        TaifexHolidayCalendar? holidays = null)
    {
        _ = catalog;
        _ = holidays;
        _resolver = resolver;
    }


    public async Task<IReadOnlyList<Bar>> LoadAsync(
        SymbolDefinition symbolDef,
        BarDataSeriesConfig config,
        UtcNanoseconds startInclusive,
        UtcNanoseconds endExclusive,
        int? maxBars,
        Func<BarDataSeriesConfig, UtcNanoseconds, UtcNanoseconds, int?, CancellationToken, Task<IReadOnlyList<Bar>>> loadOutright,
        CancellationToken cancellationToken)
    {
        if (!symbolDef.IsContinuous || symbolDef.ContinuousConfig is null)
        {
            return await loadOutright(config, startInclusive, endExclusive, maxBars, cancellationToken)
                .ConfigureAwait(false);
        }

        var segments = _resolver.GetSegmentsCoveringRange(
            symbolDef,
            startInclusive,
            endExclusive,
            config.Session);
        var root = symbolDef.ContinuousConfig.RootSymbol;
        var mode = symbolDef.ContinuousConfig.BackAdjustmentMode;
        var useDailyTradingDaySlice = IsTaifexDailyStitch(symbolDef, config);
        var stitched = new List<Bar>();
        var usedMonthly = false;
        DateOnly prevRolloverTradingDay = DateOnly.MinValue;

        foreach (var segment in segments)
        {
            var segmentBars = await LoadSegmentBarsAsync(
                    segment,
                    root,
                    config,
                    useDailyTradingDaySlice ? startInclusive : segment.SegmentStartInclusive,
                    useDailyTradingDaySlice ? endExclusive : segment.SegmentEndExclusive,
                    loadOutright,
                    cancellationToken)
                .ConfigureAwait(false);
            if (segmentBars.Count > 0)
            {
                usedMonthly = true;
            }

            if (useDailyTradingDaySlice)
            {
                stitched.AddRange(TaifexContinuousDailyBarStitch.SliceToSegment(
                    segmentBars,
                    segment,
                    prevRolloverTradingDay,
                    symbolDef.Symbol));
            }
            else
            {
                stitched.AddRange(SliceToSegment(segmentBars, segment, symbolDef.Symbol));
            }

            prevRolloverTradingDay = segment.RolloverTradingDay;
        }

        if (!usedMonthly
            && string.Equals(symbolDef.Symbol, root, StringComparison.OrdinalIgnoreCase))
        {
            var fallbackConfig = config with { InstrumentId = root };
            stitched = (await loadOutright(
                    fallbackConfig,
                    startInclusive,
                    endExclusive,
                    maxBars,
                    cancellationToken).ConfigureAwait(false)).ToList();
        }
        else
        {
            stitched = useDailyTradingDaySlice
                ? TaifexContinuousDailyBarStitch.ApplyBackAdjustment(stitched, segments, mode)
                : ApplyBackAdjustment(stitched, segments, mode);
            stitched = stitched
                .Where(b => b.StartTimestamp.Value < endExclusive.Value && b.EndTimestamp.Value > startInclusive.Value)
                .OrderBy(b => b.EndTimestamp.Value)
                .ToList();
        }

        if (maxBars is > 0 && stitched.Count > maxBars.Value)
        {
            stitched = stitched.Skip(stitched.Count - maxBars.Value).ToList();
        }

        return stitched;
    }

    private static bool IsTaifexDailyStitch(SymbolDefinition symbolDef, BarDataSeriesConfig config) =>
        string.Equals(symbolDef.Exchange, "TAIFEX", StringComparison.OrdinalIgnoreCase)
        && string.Equals(config.Interval, "1d", StringComparison.OrdinalIgnoreCase);

    private static async Task<List<Bar>> LoadSegmentBarsAsync(
        ContinuousContractSegment segment,
        string rootSymbol,
        BarDataSeriesConfig config,
        UtcNanoseconds loadStartInclusive,
        UtcNanoseconds loadEndExclusive,
        Func<BarDataSeriesConfig, UtcNanoseconds, UtcNanoseconds, int?, CancellationToken, Task<IReadOnlyList<Bar>>> loadOutright,
        CancellationToken cancellationToken)
    {
        var candidates = CandidateInstrumentIds(segment, rootSymbol).ToList();
        var byEnd = new Dictionary<long, (Bar Bar, int WinPriority)>();
        for (var i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            var winPriority = candidates.Count - i;
            var segmentConfig = config with
            {
                InstrumentId = candidate,
                SegmentExpiryYyyyMm = segment.ExpiryYyyyMm,
            };
            var bars = await loadOutright(
                    segmentConfig,
                    loadStartInclusive,
                    loadEndExclusive,
                    null,
                    cancellationToken)
                .ConfigureAwait(false);
            foreach (var bar in bars)
            {
                var key = bar.EndTimestamp.Value;
                if (!byEnd.TryGetValue(key, out var existing) || winPriority > existing.WinPriority)
                {
                    byEnd[key] = (bar, winPriority);
                }
            }
        }

        return byEnd.Values
            .Select(pair => pair.Bar)
            .OrderBy(b => b.EndTimestamp.Value)
            .ToList();
    }

    internal static IEnumerable<string> CandidateInstrumentIds(ContinuousContractSegment segment, string rootSymbol)
    {
        if (!string.IsNullOrWhiteSpace(segment.BrokerSymbol))
        {
            yield return segment.BrokerSymbol;
        }

        yield return segment.CanonicalSymbol;
        yield return $"{rootSymbol}-{segment.ExpiryYyyyMm}";
        yield return $"{rootSymbol}{segment.ExpiryYyyyMm}";
    }

    private static List<Bar> SliceToSegment(
        IReadOnlyList<Bar> bars,
        ContinuousContractSegment segment,
        string continuousSymbol)
    {
        return bars
            .Where(b =>
                b.StartTimestamp.Value < segment.SegmentEndExclusive.Value
                && b.EndTimestamp.Value > segment.SegmentStartInclusive.Value)
            .Select(b => b with
            {
                InstrumentId = new InstrumentId(continuousSymbol),
                Source = $"{b.Source}|stitched:{segment.ExpiryYyyyMm}",
            })
            .ToList();
    }

    internal static List<Bar> ApplyBackAdjustment(
        IReadOnlyList<Bar> chronological,
        IReadOnlyList<ContinuousContractSegment> segments,
        ContinuousBackAdjustmentMode mode)
    {
        if (mode == ContinuousBackAdjustmentMode.None || segments.Count <= 1 || chronological.Count == 0)
        {
            return chronological.ToList();
        }

        var result = chronological.ToList();
        var boundaries = new List<(int OldIndex, int NewIndex)>();
        for (var s = 1; s < segments.Count; s++)
        {
            var cut = segments[s].SegmentStartInclusive.Value;
            var oldIndex = result.FindLastIndex(b => b.EndTimestamp.Value <= cut);
            var newIndex = result.FindIndex(b => b.StartTimestamp.Value >= cut);
            if (oldIndex >= 0 && newIndex >= 0 && oldIndex < newIndex)
            {
                boundaries.Add((oldIndex, newIndex));
            }
        }

        if (boundaries.Count == 0)
        {
            return result;
        }

        for (var i = boundaries.Count - 1; i >= 0; i--)
        {
            var (oldIndex, newIndex) = boundaries[i];
            var oldClose = result[oldIndex].Close.Value;
            var newOpen = result[newIndex].Open.Value;
            if (oldClose == 0m || newOpen == 0m)
            {
                continue;
            }

            if (mode == ContinuousBackAdjustmentMode.Difference)
            {
                var delta = newOpen - oldClose;
                for (var j = 0; j <= oldIndex; j++)
                {
                    result[j] = ShiftBar(result[j], delta, 1m);
                }
            }
            else if (mode == ContinuousBackAdjustmentMode.Ratio)
            {
                var ratio = newOpen / oldClose;
                for (var j = 0; j <= oldIndex; j++)
                {
                    result[j] = ShiftBar(result[j], 0m, ratio);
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