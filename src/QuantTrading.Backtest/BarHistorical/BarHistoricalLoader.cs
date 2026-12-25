namespace QuantTrading.Backtest.BarHistorical;

using QuantTrading.Abstractions;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed record BarDataSeriesConfig(
    string InstrumentId,
    string Interval,
    string Session);

public sealed class BarHistoricalLoader
{
    private readonly IDataCatalog _catalog;
    private readonly TaifexHolidayCalendar? _holidays;

    public BarHistoricalLoader(IDataCatalog catalog, TradingCalendar.TaifexHolidayCalendar? holidays = null)
    {
        _catalog = catalog;
        _holidays = holidays;
    }

    public async Task<IReadOnlyList<Bar>> LoadAsync(
        BarDataSeriesConfig config,
        UtcNanoseconds startInclusive,
        UtcNanoseconds endExclusive,
        int? maxBars,
        CancellationToken cancellationToken)
    {
        if (!ChartBarInterval.TryParse(config.Interval, out _, out var minutes))
        {
            throw new NotSupportedException($"Interval '{config.Interval}' is not supported.");
        }

        List<Bar> raw;
        if (ChartBarInterval.IsWeekly(config.Interval))
        {
            raw = await LoadWeeklyAsync(config, startInclusive, endExclusive, cancellationToken).ConfigureAwait(false);
        }
        else if (string.Equals(config.Interval, "1d", StringComparison.OrdinalIgnoreCase))
        {
            raw = await LoadDailyAsync(config, startInclusive, endExclusive, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var storageType = ChartBarInterval.ToStorageBarType(config.Interval);
            var query = new BarQuery
            {
                InstrumentId = new InstrumentId(config.InstrumentId),
                BarType = storageType,
                StartInclusive = startInclusive,
                EndExclusive = endExclusive,
            };

            raw = [];
            await foreach (var bar in _catalog.ReadBarsAsync(query, cancellationToken).ConfigureAwait(false))
            {
                raw.Add(bar);
            }

            raw.Sort((a, b) => a.EndTimestamp.Value.CompareTo(b.EndTimestamp.Value));

            if (ChartBarInterval.RequiresResample(config.Interval))
            {
                raw = BarResampler.Resample(raw, minutes, config.Session, _holidays).ToList();
                raw = TaipeiSessionBarFilter.Filter(raw, config.Session).ToList();
            }
            else
            {
                raw = TaipeiSessionBarFilter.Filter(raw, config.Session).ToList();
            }
        }

        if (maxBars is > 0 && raw.Count > maxBars.Value)
        {
            raw = raw.Skip(raw.Count - maxBars.Value).ToList();
        }

        return raw;
    }

    private async Task<List<Bar>> LoadDailyAsync(
        BarDataSeriesConfig config,
        UtcNanoseconds startInclusive,
        UtcNanoseconds endExclusive,
        CancellationToken cancellationToken)
    {
        var daily = await ReadBarsAsync(
            config.InstrumentId,
            BarAggregation.OneDay,
            startInclusive,
            endExclusive,
            cancellationToken).ConfigureAwait(false);

        if (daily.Count == 0)
        {
            var oneMinute = await ReadBarsAsync(
                config.InstrumentId,
                BarAggregation.OneMinute,
                startInclusive,
                endExclusive,
                cancellationToken).ConfigureAwait(false);
            oneMinute.Sort((a, b) => a.EndTimestamp.Value.CompareTo(b.EndTimestamp.Value));
            return BarResampler.Resample(oneMinute, 24 * 60, config.Session, _holidays).ToList();
        }

        daily.Sort((a, b) => a.EndTimestamp.Value.CompareTo(b.EndTimestamp.Value));
        return daily;
    }

    private async Task<List<Bar>> LoadWeeklyAsync(
        BarDataSeriesConfig config,
        UtcNanoseconds startInclusive,
        UtcNanoseconds endExclusive,
        CancellationToken cancellationToken)
    {
        var daily = await ReadBarsAsync(
            config.InstrumentId,
            BarAggregation.OneDay,
            startInclusive,
            endExclusive,
            cancellationToken).ConfigureAwait(false);

        if (daily.Count == 0)
        {
            daily = await LoadDailyAsync(config, startInclusive, endExclusive, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            daily.Sort((a, b) => a.EndTimestamp.Value.CompareTo(b.EndTimestamp.Value));
        }

        var weekly = BarWeeklyResampler.Aggregate(daily);
        return weekly
            .Where(b => b.StartTimestamp.Value < endExclusive.Value && b.EndTimestamp.Value > startInclusive.Value)
            .ToList();
    }

    private async Task<List<Bar>> ReadBarsAsync(
        string instrumentId,
        BarType barType,
        UtcNanoseconds startInclusive,
        UtcNanoseconds endExclusive,
        CancellationToken cancellationToken)
    {
        var query = new BarQuery
        {
            InstrumentId = new InstrumentId(instrumentId),
            BarType = barType,
            StartInclusive = startInclusive,
            EndExclusive = endExclusive,
        };

        var bars = new List<Bar>();
        await foreach (var bar in _catalog.ReadBarsAsync(query, cancellationToken).ConfigureAwait(false))
        {
            bars.Add(bar);
        }

        return bars;
    }
}