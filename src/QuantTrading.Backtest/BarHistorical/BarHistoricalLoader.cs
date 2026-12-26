namespace QuantTrading.Backtest.BarHistorical;

using QuantTrading.Abstractions;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed record BarDataSeriesConfig(
    string InstrumentId,
    string Interval,
    string Session,
    string? SegmentExpiryYyyyMm = null);

public sealed class BarHistoricalLoader
{
    private readonly IDataCatalog _catalog;
    private readonly TaifexHolidayCalendar? _holidays;
    private readonly Func<string, SymbolDefinition?>? _symbolLookup;
    private readonly ContinuousBarStitcher? _continuousStitcher;
    private readonly ICanonicalSymbolMapper? _canonicalMapper;
    private readonly Func<string, DateTimeOffset, string?>? _resolveFrontMonthOutright;
    private readonly Func<string, (string StorageSourceId, string SymbolCode)?>? _resolveBarStorageSlot;

    public BarHistoricalLoader(
        IDataCatalog catalog,
        TradingCalendar.TaifexHolidayCalendar? holidays = null,
        Func<string, SymbolDefinition?>? symbolLookup = null,
        SymbolContinuousContractResolver? continuousResolver = null,
        ICanonicalSymbolMapper? canonicalMapper = null,
        Func<string, DateTimeOffset, string?>? resolveFrontMonthOutright = null,
        Func<string, (string StorageSourceId, string SymbolCode)?>? resolveBarStorageSlot = null)
    {
        _catalog = catalog;
        _holidays = holidays;
        _symbolLookup = symbolLookup;
        _canonicalMapper = canonicalMapper;
        _resolveFrontMonthOutright = resolveFrontMonthOutright;
        _resolveBarStorageSlot = resolveBarStorageSlot;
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

        var requestSlot = TryGetStrictStorageSlot(config.InstrumentId);
        var continuousSlot = symbolDef is { IsContinuous: true }
            ? TryGetStrictStorageSlot(canonicalInstrumentId) ?? requestSlot
            : null;

        async Task<IReadOnlyList<Bar>> LoadOutrightChainAsync(
            BarDataSeriesConfig seriesConfig,
            UtcNanoseconds start,
            UtcNanoseconds end,
            int? max,
            CancellationToken ct)
        {
            var canonicalDef = _symbolLookup?.Invoke(canonicalInstrumentId) ?? symbolDef;
            if (continuousSlot is not null)
            {
                return await LoadOutrightExactInstrumentAsync(
                        seriesConfig,
                        ResolveOutrightSymbolDefinition(
                            seriesConfig.InstrumentId,
                            canonicalInstrumentId,
                            canonicalDef),
                        start,
                        end,
                        max,
                        intervalMinutes,
                        ct,
                        continuousSlot.Value.StorageSourceId)
                    .ConfigureAwait(false);
            }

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
            if (merged is { Count: > 0 })
            {
                return merged;
            }

            return await LoadOutrightAsync(
                    seriesConfig,
                    canonicalInstrumentId,
                    canonicalDef,
                    ResolveOutrightSymbolDefinition(seriesConfig.InstrumentId, canonicalInstrumentId, canonicalDef),
                    start,
                    end,
                    max,
                    intervalMinutes,
                    ct)
                .ConfigureAwait(false);
        }

        if (requestSlot is not null && symbolDef is not { IsContinuous: true })
        {
            return await LoadStrictStorageSlotAsync(
                    config,
                    symbolDef,
                    requestSlot.Value,
                    startInclusive,
                    endExclusive,
                    maxBars,
                    intervalMinutes,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (symbolDef is { IsContinuous: true })
        {
            IReadOnlyList<Bar> directSlotBars = [];
            if (requestSlot is not null)
            {
                directSlotBars = await LoadStrictStorageSlotAsync(
                        config,
                        symbolDef,
                        requestSlot.Value,
                        startInclusive,
                        endExclusive,
                        maxBars,
                        intervalMinutes,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (_continuousStitcher is not null)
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

                var merged = MergeContinuousSeries(
                    stitched,
                    directSlotBars,
                    config.InstrumentId,
                    maxBars);
                if (merged.Count > 0)
                {
                    return merged;
                }
            }
            else if (directSlotBars.Count > 0)
            {
                return directSlotBars;
            }
        }

        if (requestSlot is not null)
        {
            return [];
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
        if (multiSource is { Count: > 0 })
        {
            return multiSource;
        }

        return await LoadOutrightAsync(
                config,
                canonicalInstrumentId,
                symbolDef,
                symbolDef,
                startInclusive,
                endExclusive,
                maxBars,
                intervalMinutes,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private (string StorageSourceId, string SymbolCode)? TryGetStrictStorageSlot(string instrumentId) =>
        _resolveBarStorageSlot?.Invoke(instrumentId);

    private async Task<IReadOnlyList<Bar>> LoadStrictStorageSlotAsync(
        BarDataSeriesConfig config,
        SymbolDefinition? symbolDef,
        (string StorageSourceId, string SymbolCode) slot,
        UtcNanoseconds startInclusive,
        UtcNanoseconds endExclusive,
        int? maxBars,
        int intervalMinutes,
        CancellationToken cancellationToken)
    {
        var storageConfig = config with { InstrumentId = slot.SymbolCode };
        var bars = await LoadOutrightExactInstrumentAsync(
            storageConfig,
            symbolDef ?? _symbolLookup?.Invoke(slot.SymbolCode),
            startInclusive,
            endExclusive,
            maxBars,
            intervalMinutes,
            cancellationToken,
            slot.StorageSourceId).ConfigureAwait(false);
        if (bars.Count == 0
            || string.Equals(config.InstrumentId, slot.SymbolCode, StringComparison.OrdinalIgnoreCase))
        {
            return bars;
        }

        var canonicalId = new InstrumentId(config.InstrumentId);
        return bars.Select(b => b with { InstrumentId = canonicalId }).ToList();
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

        var only = enabled[0];
        var bars = await LoadSingleSourceWithCandidatesAsync(
                config,
                canonicalInstrumentId,
                canonicalDef,
                only,
                mapping,
                startInclusive,
                endExclusive,
                maxBars: null,
                intervalMinutes,
                cancellationToken)
            .ConfigureAwait(false);
        return TrimBars(MultiSourceBarMerger.Merge([bars], mapping.MergeMode, canonicalInstrumentId), maxBars);
    }

    private static IReadOnlyList<Bar> TrimBars(IReadOnlyList<Bar> bars, int? maxBars)
    {
        if (maxBars is not > 0 || bars.Count <= maxBars.Value)
        {
            return bars;
        }

        return bars.Skip(bars.Count - maxBars.Value).ToList();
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
        enabled = mapping.DataSources.Where(d => d.Enabled).OrderBy(d => d.Priority).Take(1).ToList();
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

            if (!string.IsNullOrWhiteSpace(root)
                && BarStorageInstrumentResolver.IsInstrumentUnderContinuousRoot(requestInstrumentId, root, canonicalDef))
            {
                return true;
            }

            return false;
        }

        if (canonicalDef is not null || _resolveBarStorageSlot?.Invoke(canonicalInstrumentId) is not null)
        {
            return enabled.Count > 0;
        }

        var only = enabled[0];
        return !string.Equals(only.SymbolCode, canonicalInstrumentId, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<IReadOnlyList<Bar>> LoadSingleSourceWithCandidatesAsync(
        BarDataSeriesConfig config,
        string canonicalInstrumentId,
        SymbolDefinition? canonicalDef,
        SymbolDataSourceEntry source,
        SymbolSourceMapping mapping,
        UtcNanoseconds startInclusive,
        UtcNanoseconds endExclusive,
        int? maxBars,
        int intervalMinutes,
        CancellationToken cancellationToken)
    {
        var asOf = DateTimeOffset.FromUnixTimeMilliseconds(startInclusive.Value / 1_000_000L);
        var candidates = BarStorageInstrumentResolver.GetReadCandidates(
            canonicalInstrumentId,
            canonicalDef,
            source,
            mapping,
            config.SegmentExpiryYyyyMm,
            asOf,
            _resolveFrontMonthOutright);

        var storageSourceId = SymbolDataSourceStorage.ResolveSourceId(source);
        foreach (var candidate in candidates)
        {
            var seriesConfig = config with { InstrumentId = candidate };
            var bars = await LoadOutrightExactInstrumentAsync(
                    seriesConfig,
                    _symbolLookup?.Invoke(candidate),
                    startInclusive,
                    endExclusive,
                    maxBars,
                    intervalMinutes,
                    cancellationToken,
                    storageSourceId)
                .ConfigureAwait(false);
            if (bars.Count > 0)
            {
                return bars;
            }
        }

        return [];
    }

    private async Task<IReadOnlyList<Bar>> LoadOutrightAsync(
        BarDataSeriesConfig config,
        string canonicalInstrumentId,
        SymbolDefinition? canonicalDef,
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
            raw = ShouldUseStorageCandidateExpansion(canonicalInstrumentId, config.InstrumentId)
                ? await LoadWeeklyWithCandidatesAsync(
                    config,
                    canonicalInstrumentId,
                    canonicalDef,
                    startInclusive,
                    endExclusive,
                    cancellationToken).ConfigureAwait(false)
                : await LoadWeeklyAsync(config, startInclusive, endExclusive, cancellationToken).ConfigureAwait(false);
        }
        else if (string.Equals(config.Interval, "1d", StringComparison.OrdinalIgnoreCase))
        {
            raw = ShouldUseStorageCandidateExpansion(canonicalInstrumentId, config.InstrumentId)
                ? await LoadDailyWithCandidatesAsync(
                    config,
                    canonicalInstrumentId,
                    canonicalDef,
                    symbolDef,
                    startInclusive,
                    endExclusive,
                    cancellationToken).ConfigureAwait(false)
                : await LoadDailyAsync(config, startInclusive, endExclusive, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            raw = await ReadMinuteBarsWithFallbackCandidatesAsync(
                config,
                canonicalInstrumentId,
                canonicalDef,
                symbolDef,
                startInclusive,
                endExclusive,
                cancellationToken).ConfigureAwait(false);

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

    private async Task<IReadOnlyList<Bar>> LoadOutrightExactInstrumentAsync(
        BarDataSeriesConfig config,
        SymbolDefinition? symbolDef,
        UtcNanoseconds startInclusive,
        UtcNanoseconds endExclusive,
        int? maxBars,
        int intervalMinutes,
        CancellationToken cancellationToken,
        string? storageSourceId = null)
    {
        config = ResolveContinuousDataInstrument(config, symbolDef);
        List<Bar> raw;
        if (ChartBarInterval.IsWeekly(config.Interval))
        {
            raw = await LoadWeeklyAsync(config, startInclusive, endExclusive, cancellationToken, storageSourceId)
                .ConfigureAwait(false);
        }
        else if (string.Equals(config.Interval, "1d", StringComparison.OrdinalIgnoreCase))
        {
            raw = await LoadDailyAsync(config, startInclusive, endExclusive, cancellationToken, storageSourceId)
                .ConfigureAwait(false);
        }
        else
        {
            var storageType = ChartBarInterval.ToStorageBarType(config.Interval);
            raw = await ReadBarsAsync(
                    config.InstrumentId,
                    storageType,
                    startInclusive,
                    endExclusive,
                    cancellationToken,
                    storageSourceId)
                .ConfigureAwait(false);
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

        return TrimBars(raw, maxBars).ToList();
    }

    private async Task<List<Bar>> LoadDailyWithCandidatesAsync(
        BarDataSeriesConfig config,
        string canonicalInstrumentId,
        SymbolDefinition? canonicalDef,
        SymbolDefinition? symbolDef,
        UtcNanoseconds startInclusive,
        UtcNanoseconds endExclusive,
        CancellationToken cancellationToken)
    {
        var daily = await LoadBarsWithStorageCandidatesAsync(
            config,
            canonicalInstrumentId,
            canonicalDef,
            BarAggregation.OneDay,
            startInclusive,
            endExclusive,
            cancellationToken).ConfigureAwait(false);

        if (daily.Count == 0)
        {
            var oneMinute = await ReadMinuteBarsWithFallbackCandidatesAsync(
                config,
                canonicalInstrumentId,
                canonicalDef,
                symbolDef,
                startInclusive,
                endExclusive,
                cancellationToken).ConfigureAwait(false);
            oneMinute.Sort((a, b) => a.EndTimestamp.Value.CompareTo(b.EndTimestamp.Value));
            return BarResampler.Resample(oneMinute, 24 * 60, config.Session, _holidays).ToList();
        }

        daily.Sort((a, b) => a.EndTimestamp.Value.CompareTo(b.EndTimestamp.Value));
        return daily;
    }

    private async Task<List<Bar>> LoadDailyAsync(
        BarDataSeriesConfig config,
        UtcNanoseconds startInclusive,
        UtcNanoseconds endExclusive,
        CancellationToken cancellationToken,
        string? storageSourceId = null)
    {
        var daily = await ReadBarsAsync(
            config.InstrumentId,
            BarAggregation.OneDay,
            startInclusive,
            endExclusive,
            cancellationToken,
            storageSourceId).ConfigureAwait(false);

        if (daily.Count == 0)
        {
            var oneMinute = await ReadBarsAsync(
                config.InstrumentId,
                BarAggregation.OneMinute,
                startInclusive,
                endExclusive,
                cancellationToken,
                storageSourceId).ConfigureAwait(false);
            oneMinute.Sort((a, b) => a.EndTimestamp.Value.CompareTo(b.EndTimestamp.Value));
            return BarResampler.Resample(oneMinute, 24 * 60, config.Session, _holidays).ToList();
        }

        daily.Sort((a, b) => a.EndTimestamp.Value.CompareTo(b.EndTimestamp.Value));
        return daily;
    }

    private async Task<List<Bar>> LoadWeeklyWithCandidatesAsync(
        BarDataSeriesConfig config,
        string canonicalInstrumentId,
        SymbolDefinition? canonicalDef,
        UtcNanoseconds startInclusive,
        UtcNanoseconds endExclusive,
        CancellationToken cancellationToken)
    {
        var daily = await LoadDailyWithCandidatesAsync(
            config,
            canonicalInstrumentId,
            canonicalDef,
            _symbolLookup?.Invoke(config.InstrumentId),
            startInclusive,
            endExclusive,
            cancellationToken).ConfigureAwait(false);

        var weekly = BarWeeklyResampler.Aggregate(daily);
        return weekly
            .Where(b => b.StartTimestamp.Value < endExclusive.Value && b.EndTimestamp.Value > startInclusive.Value)
            .ToList();
    }

    private async Task<List<Bar>> LoadWeeklyAsync(
        BarDataSeriesConfig config,
        UtcNanoseconds startInclusive,
        UtcNanoseconds endExclusive,
        CancellationToken cancellationToken,
        string? storageSourceId = null)
    {
        var daily = await ReadBarsAsync(
            config.InstrumentId,
            BarAggregation.OneDay,
            startInclusive,
            endExclusive,
            cancellationToken,
            storageSourceId).ConfigureAwait(false);

        if (daily.Count == 0)
        {
            daily = await LoadDailyAsync(config, startInclusive, endExclusive, cancellationToken, storageSourceId)
                .ConfigureAwait(false);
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
        CancellationToken cancellationToken,
        string? storageSourceId = null)
    {
        var query = new BarQuery
        {
            InstrumentId = new InstrumentId(instrumentId),
            BarType = barType,
            StartInclusive = startInclusive,
            EndExclusive = endExclusive,
            StorageSourceId = storageSourceId,
        };

        var bars = new List<Bar>();
        await foreach (var bar in _catalog.ReadBarsAsync(query, cancellationToken).ConfigureAwait(false))
        {
            bars.Add(bar);
        }

        if (bars.Count == 0 && string.IsNullOrWhiteSpace(storageSourceId))
        {
            foreach (var fallbackSource in InferStorageFallbackSourceIds(instrumentId))
            {
                var fallbackQuery = query with { StorageSourceId = fallbackSource };
                await foreach (var bar in _catalog.ReadBarsAsync(fallbackQuery, cancellationToken).ConfigureAwait(false))
                {
                    bars.Add(bar);
                }

                if (bars.Count > 0)
                {
                    break;
                }
            }
        }

        return bars;
    }

    private static IEnumerable<string> InferStorageFallbackSourceIds(string instrumentId)
    {
        if (BarStorageInstrumentResolver.IsBrokerMonthContract(instrumentId))
        {
            yield return CatalogDataSourceIds.Fubon;
            yield break;
        }

        var dash = instrumentId.IndexOf('-', StringComparison.Ordinal);
        if (dash > 0 && dash < instrumentId.Length - 1)
        {
            var tail = instrumentId[(dash + 1)..];
            if (tail.Length == 6 && tail.All(char.IsDigit))
            {
                yield return CatalogDataSourceIds.Taifex;
            }
        }
    }

    private async Task<List<Bar>> ReadMinuteBarsWithFallbackCandidatesAsync(
        BarDataSeriesConfig config,
        string canonicalInstrumentId,
        SymbolDefinition? canonicalDef,
        SymbolDefinition? symbolDef,
        UtcNanoseconds startInclusive,
        UtcNanoseconds endExclusive,
        CancellationToken cancellationToken)
    {
        var storageType = ChartBarInterval.ToStorageBarType(config.Interval);
        if (_canonicalMapper is null || !ShouldUseStorageCandidateExpansion(canonicalInstrumentId, config.InstrumentId))
        {
            return await ReadBarsAsync(config.InstrumentId, storageType, startInclusive, endExclusive, cancellationToken)
                .ConfigureAwait(false);
        }

        var mapping = _canonicalMapper.GetEffectiveMapping(canonicalInstrumentId);
        var enabled = mapping.DataSources.Where(d => d.Enabled).OrderBy(d => d.Priority).ToList();
        if (enabled.Count == 0)
        {
            return await ReadBarsAsync(config.InstrumentId, storageType, startInclusive, endExclusive, cancellationToken)
                .ConfigureAwait(false);
        }

        var asOf = DateTimeOffset.FromUnixTimeMilliseconds(startInclusive.Value / 1_000_000L);
        foreach (var source in enabled)
        {
            var storageSourceId = SymbolDataSourceStorage.ResolveSourceId(source);
            var candidates = BarStorageInstrumentResolver.GetReadCandidates(
                canonicalInstrumentId,
                canonicalDef,
                source,
                mapping,
                config.SegmentExpiryYyyyMm,
                asOf,
                _resolveFrontMonthOutright);
            foreach (var candidate in candidates)
            {
                var bars = await ReadBarsAsync(
                        candidate,
                        storageType,
                        startInclusive,
                        endExclusive,
                        cancellationToken,
                        storageSourceId)
                    .ConfigureAwait(false);
                if (bars.Count > 0)
                {
                    return bars;
                }
            }
        }

        return await ReadBarsAsync(config.InstrumentId, storageType, startInclusive, endExclusive, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<List<Bar>> LoadBarsWithStorageCandidatesAsync(
        BarDataSeriesConfig config,
        string canonicalInstrumentId,
        SymbolDefinition? canonicalDef,
        BarType barType,
        UtcNanoseconds startInclusive,
        UtcNanoseconds endExclusive,
        CancellationToken cancellationToken)
    {
        if (_canonicalMapper is null || !ShouldUseStorageCandidateExpansion(canonicalInstrumentId, config.InstrumentId))
        {
            return await ReadBarsAsync(config.InstrumentId, barType, startInclusive, endExclusive, cancellationToken)
                .ConfigureAwait(false);
        }

        var mapping = _canonicalMapper.GetEffectiveMapping(canonicalInstrumentId);
        var enabled = mapping.DataSources.Where(d => d.Enabled).OrderBy(d => d.Priority).ToList();
        if (enabled.Count == 0)
        {
            return await ReadBarsAsync(config.InstrumentId, barType, startInclusive, endExclusive, cancellationToken)
                .ConfigureAwait(false);
        }

        var asOf = DateTimeOffset.FromUnixTimeMilliseconds(startInclusive.Value / 1_000_000L);
        foreach (var source in enabled)
        {
            var storageSourceId = SymbolDataSourceStorage.ResolveSourceId(source);
            var candidates = BarStorageInstrumentResolver.GetReadCandidates(
                canonicalInstrumentId,
                canonicalDef,
                source,
                mapping,
                config.SegmentExpiryYyyyMm,
                asOf,
                _resolveFrontMonthOutright);
            foreach (var candidate in candidates)
            {
                var bars = await ReadBarsAsync(
                        candidate,
                        barType,
                        startInclusive,
                        endExclusive,
                        cancellationToken,
                        storageSourceId)
                    .ConfigureAwait(false);
                if (bars.Count > 0)
                {
                    return bars;
                }
            }
        }

        return await ReadBarsAsync(config.InstrumentId, barType, startInclusive, endExclusive, cancellationToken)
            .ConfigureAwait(false);
    }

    private bool ShouldUseStorageCandidateExpansion(string canonicalInstrumentId, string requestInstrumentId)
    {
        if (!string.Equals(canonicalInstrumentId, requestInstrumentId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (requestInstrumentId.Contains('-', StringComparison.Ordinal))
        {
            return false;
        }

        if (BarStorageInstrumentResolver.IsBrokerMonthContract(requestInstrumentId))
        {
            return false;
        }

        if (_resolveBarStorageSlot?.Invoke(canonicalInstrumentId) is not null)
        {
            return false;
        }

        return !requestInstrumentId.All(char.IsDigit);
    }

    private static BarDataSeriesConfig ResolveContinuousDataInstrument(
        BarDataSeriesConfig config,
        SymbolDefinition? symbolDef)
    {
        if (symbolDef is not { IsContinuous: true, ContinuousConfig: { } continuous })
        {
            return config;
        }

        if (string.Equals(config.InstrumentId, symbolDef.Symbol, StringComparison.OrdinalIgnoreCase))
        {
            return config;
        }

        if (!string.Equals(config.InstrumentId, continuous.RootSymbol, StringComparison.OrdinalIgnoreCase))
        {
            return config;
        }

        return config with { InstrumentId = continuous.RootSymbol };
    }

    private static List<Bar> MergeContinuousSeries(
        IReadOnlyList<Bar> stitched,
        IReadOnlyList<Bar> directSlot,
        string instrumentId,
        int? maxBars)
    {
        var canonicalId = new InstrumentId(instrumentId);
        var byEnd = new Dictionary<long, Bar>();
        foreach (var bar in stitched)
        {
            byEnd[bar.EndTimestamp.Value] = bar with { InstrumentId = canonicalId };
        }

        foreach (var bar in directSlot)
        {
            byEnd[bar.EndTimestamp.Value] = bar with { InstrumentId = canonicalId };
        }

        var merged = byEnd.Values.OrderBy(b => b.EndTimestamp.Value).ToList();
        return TrimBars(merged, maxBars).ToList();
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