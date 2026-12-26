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
    private readonly Func<string, SymbolDefinition?>? _symbolLookup;
    private readonly ContinuousBarStitcher? _continuousStitcher;
    private readonly ICanonicalSymbolMapper? _canonicalMapper;

    public BarHistoricalLoader(
        IDataCatalog catalog,
        TradingCalendar.TaifexHolidayCalendar? holidays = null,
        Func<string, SymbolDefinition?>? symbolLookup = null,
        SymbolContinuousContractResolver? continuousResolver = null,
        ICanonicalSymbolMapper? canonicalMapper = null)
    {
        _catalog = catalog;
        _holidays = holidays;
        _symbolLookup = symbolLookup;
        _canonicalMapper = canonicalMapper;
        _continuousStitcher = continuousResolver is null
            ? null
            : new ContinuousBarStitcher(catalog, continuousResolver, holidays);
    }

    public async Task<IReadOnlyList<Bar>> LoadAsync(
        BarDataSeriesConfig config,
        UtcNanoseconds startInclusive,
        UtcNanoseconds endExclusive,
        int? maxBars,
        CancellationToken cancellationToken)
    {
        if (!ChartBarInterval.TryParse(config.Interval, out _, out var intervalMinutes))
        {
            throw new NotSupportedException($"Interval '{config.Interval}' is not supported.");
        }

        var symbolDef = _symbolLookup?.Invoke(config.InstrumentId);
        var canonicalInstrumentId = symbolDef is { IsContinuous: true } continuous
            ? continuous.Symbol
            : config.InstrumentId;

        async Task<IReadOnlyList<Bar>> LoadOutrightChainAsync(
            BarDataSeriesConfig seriesConfig,
            UtcNanoseconds start,
            UtcNanoseconds end,
            int? max,
            CancellationToken ct)
        {
            var canonicalDef = _symbolLookup?.Invoke(canonicalInstrumentId) ?? symbolDef;
            var merged = await TryLoadMultiSourceAsync(
                    seriesConfig,
                    canonicalInstrumentId,
                    canonicalDef,
                    start,
                    end,
                    max,
                    intervalMinutes,
                    ct)
                .ConfigureAwait(false);
            if (merged is not null)
            {
                return merged;
            }

            return await LoadOutrightAsync(
                    seriesConfig,
                    ResolveOutrightSymbolDefinition(seriesConfig.InstrumentId, canonicalInstrumentId, canonicalDef),
                    start,
                    end,
                    max,
                    intervalMinutes,
                    ct)
                .ConfigureAwait(false);
        }

        if (_continuousStitcher is not null && symbolDef is { IsContinuous: true })
        {
            var stitched = (await _continuousStitcher.LoadAsync(
                symbolDef,
                config,
                startInclusive,
                endExclusive,
                maxBars,
                LoadOutrightChainAsync,
                cancellationToken).ConfigureAwait(false)).ToList();
            if (!ChartBarInterval.IsWeekly(config.Interval)
                && !string.Equals(config.Interval, "1d", StringComparison.OrdinalIgnoreCase))
            {
                stitched = ApplySessionFilter(stitched, config, symbolDef);
            }

            return stitched;
        }

        var multiSource = await TryLoadMultiSourceAsync(
                config,
                canonicalInstrumentId,
                symbolDef,
                startInclusive,
                endExclusive,
                maxBars,
                intervalMinutes,
                cancellationToken)
            .ConfigureAwait(false);
        if (multiSource is not null)
        {
            return multiSource;
        }

        return await LoadOutrightAsync(
                config,
                symbolDef,
                startInclusive,
                endExclusive,
                maxBars,
                intervalMinutes,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<Bar>?> TryLoadMultiSourceAsync(
        BarDataSeriesConfig config,
        string canonicalInstrumentId,
        SymbolDefinition? canonicalDef,
        UtcNanoseconds startInclusive,
        UtcNanoseconds endExclusive,
        int? maxBars,
        int intervalMinutes,
        CancellationToken cancellationToken)
    {
        if (_canonicalMapper is null)
        {
            return null;
        }

        if (!ShouldMergeDataSources(config.InstrumentId, canonicalInstrumentId, canonicalDef, out var mapping, out var enabled))
        {
            return null;
        }

        if (enabled.Count == 1)
        {
            var only = enabled[0];
            var seriesConfig = config with { InstrumentId = only.SymbolCode };
            var bars = await LoadOutrightAsync(
                    seriesConfig,
                    _symbolLookup?.Invoke(only.SymbolCode),
                    startInclusive,
                    endExclusive,
                    maxBars,
                    intervalMinutes,
                    cancellationToken)
                .ConfigureAwait(false);
            return MultiSourceBarMerger.Merge([bars], mapping.MergeMode, canonicalInstrumentId);
        }

        var series = new List<IReadOnlyList<Bar>>();
        foreach (var source in enabled)
        {
            var seriesConfig = config with { InstrumentId = source.SymbolCode };
            var bars = await LoadOutrightAsync(
                    seriesConfig,
                    _symbolLookup?.Invoke(source.SymbolCode),
                    startInclusive,
                    endExclusive,
                    maxBars,
                    intervalMinutes,
                    cancellationToken)
                .ConfigureAwait(false);
            series.Add(bars);
        }

        return MultiSourceBarMerger.Merge(series, mapping.MergeMode, canonicalInstrumentId);
    }

    /// <summary>
    /// Monthly/broker segment loads must not inherit the continuous symbol definition (lookup lambdas
    /// often return the continuous def for every id). That would rewrite segment ids to the product root.
    /// </summary>
    private SymbolDefinition? ResolveOutrightSymbolDefinition(
        string requestInstrumentId,
        string canonicalInstrumentId,
        SymbolDefinition? canonicalDef)
    {
        if (canonicalDef is not { IsContinuous: true })
        {
            return _symbolLookup?.Invoke(requestInstrumentId);
        }

        if (string.Equals(requestInstrumentId, canonicalInstrumentId, StringComparison.OrdinalIgnoreCase))
        {
            return canonicalDef;
        }

        var root = canonicalDef.ContinuousConfig?.RootSymbol;
        if (!string.IsNullOrWhiteSpace(root)
            && string.Equals(requestInstrumentId, root, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return null;
    }

    private bool ShouldMergeDataSources(
        string requestInstrumentId,
        string canonicalInstrumentId,
        SymbolDefinition? canonicalDef,
        out SymbolSourceMapping mapping,
        out List<SymbolDataSourceEntry> enabled)
    {
        mapping = _canonicalMapper!.GetEffectiveMapping(canonicalInstrumentId);
        enabled = mapping.DataSources.Where(d => d.Enabled).OrderBy(d => d.Priority).ToList();
        if (enabled.Count == 0)
        {
            return false;
        }

        if (canonicalDef is { IsContinuous: true })
        {
            var root = canonicalDef.ContinuousConfig?.RootSymbol;
            if (enabled.Any(d => string.Equals(d.SymbolCode, requestInstrumentId, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(root)
                && string.Equals(requestInstrumentId, root, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        if (enabled.Count > 1)
        {
            return true;
        }

        var only = enabled[0];
        return !string.Equals(only.SymbolCode, canonicalInstrumentId, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<IReadOnlyList<Bar>> LoadOutrightAsync(
        BarDataSeriesConfig config,
        SymbolDefinition? symbolDef,
        UtcNanoseconds startInclusive,
        UtcNanoseconds endExclusive,
        int? maxBars,
        int intervalMinutes,
        CancellationToken cancellationToken)
    {
        config = ResolveContinuousDataInstrument(config, symbolDef);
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
                raw = BarResampler.Resample(raw, intervalMinutes, config.Session, _holidays).ToList();
                raw = ApplySessionFilter(raw, config, symbolDef);
            }
            else
            {
                raw = ApplySessionFilter(raw, config, symbolDef);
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

    private static BarDataSeriesConfig ResolveContinuousDataInstrument(
        BarDataSeriesConfig config,
        SymbolDefinition? symbolDef)
    {
        if (symbolDef is not { IsContinuous: true, ContinuousConfig: { } continuous })
        {
            return config;
        }

        return config with { InstrumentId = continuous.RootSymbol };
    }

    private static List<Bar> ApplySessionFilter(
        List<Bar> raw,
        BarDataSeriesConfig config,
        SymbolDefinition? symbolDef)
    {
        if (symbolDef is { Sessions.Count: > 0 })
        {
            var sessions = SelectSessionsForMode(symbolDef.Sessions, config.Session);
            return CustomSessionFilter.FilterBars(raw, sessions, symbolDef.SessionTimeZone).ToList();
        }

        return TaipeiSessionBarFilter.Filter(raw, config.Session).ToList();
    }

    private static IReadOnlyList<TradingSessionRule> SelectSessionsForMode(
        IReadOnlyList<TradingSessionRule> sessions,
        string sessionMode)
    {
        var mode = sessionMode.Trim().ToLowerInvariant();
        if (mode is "all" or "both")
        {
            return sessions;
        }

        if (mode is "regular")
        {
            return sessions.Where(s => s.SessionEnd || string.Equals(s.Label, "日盤", StringComparison.Ordinal))
                .DefaultIfEmpty(sessions.First())
                .ToList();
        }

        if (mode is "afterhours" or "after_hours")
        {
            return sessions.Where(s => !s.SessionEnd || string.Equals(s.Label, "夜盤", StringComparison.Ordinal))
                .Where(s => !s.SessionEnd)
                .DefaultIfEmpty(sessions.Last())
                .ToList();
        }

        return sessions;
    }
}