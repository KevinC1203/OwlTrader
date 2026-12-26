namespace QuantTrading.Charts;

using QuantTrading.Abstractions;
using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Charts.Settings;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class ChartReadService
{
    private readonly ChartInstrumentRegistry _instruments;
    private readonly BarHistoricalLoader _barLoader;
    private readonly Func<string, string, long, long, string?, CancellationToken, Task>? _ensureHistory;
    private readonly Func<string, IReadOnlyList<ChartSymbolEntry>>? _extraSearch;
    private readonly IDataCatalog _catalog;
    private readonly Settings.SymbolSettingsStore? _symbolSettings;

    public ChartReadService(
        IDataCatalog catalog,
        ChartInstrumentRegistry instruments,
        Func<string, string, long, long, string?, CancellationToken, Task>? ensureHistory = null,
        Func<string, IReadOnlyList<ChartSymbolEntry>>? extraSearch = null,
        TaifexHolidayCalendar? holidays = null,
        Settings.SymbolSettingsStore? symbolSettings = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
        _instruments = instruments ?? throw new ArgumentNullException(nameof(instruments));
        _symbolSettings = symbolSettings;
        _barLoader = new BarHistoricalLoader(
            catalog,
            holidays,
            symbolSettings is null ? null : symbolSettings.TryGet,
            symbolSettings?.CreateContinuousResolver(catalog),
            symbolSettings?.CreateCanonicalMapper(),
            symbolSettings is null
                ? null
                : (sym, asOf) => symbolSettings.TryResolveFrontMonthOutright(sym, asOf),
            symbolSettings is null ? null : symbolSettings.TryResolveBarStorageSlot);
        _ensureHistory = ensureHistory;
        _extraSearch = extraSearch;
    }

    public async Task<IReadOnlyList<object>> GetBarsAsync(
        string symbol,
        string exchange,
        string interval,
        long? fromUtcSeconds,
        long? toUtcSeconds,
        int? countBack,
        CancellationToken cancellationToken,
        string? session = null)
    {
        _ = exchange;
        if (!ChartBarMapper.TryParseInterval(interval, out var normalizedInterval))
        {
            return [];
        }

        var sessionMode = NormalizeSession(session);
        var nowSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var toNs = ChartBarMapper.UtcSecondsToNanoseconds(toUtcSeconds ?? nowSeconds);
        var fromSeconds = fromUtcSeconds ?? (nowSeconds - DefaultLookbackSeconds(normalizedInterval));
        if (_ensureHistory is not null)
        {
            try
            {
                await _ensureHistory(symbol, normalizedInterval, fromSeconds, toUtcSeconds ?? nowSeconds, sessionMode, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException)
            {
                // Chart still reads whatever parquet already has.
            }
        }

        var fromNs = ChartBarMapper.UtcSecondsToNanoseconds(fromSeconds);
        var bars = await LoadChartBarsAsync(
                symbol,
                normalizedInterval,
                sessionMode,
                fromNs,
                toNs,
                countBack,
                cancellationToken)
            .ConfigureAwait(false);

        return bars.Select(SerializeBar).ToList();
    }

    public async Task<object> GetBarsPageAsync(
        string symbol,
        string exchange,
        string interval,
        long beforeUtcSeconds,
        int countBack,
        CancellationToken cancellationToken,
        string? session = null)
    {
        _ = exchange;
        if (!ChartBarMapper.TryParseInterval(interval, out var normalizedInterval))
        {
            return new { bars = Array.Empty<object>(), hasMore = false, nextBefore = (long?)beforeUtcSeconds };
        }

        var sessionMode = NormalizeSession(session);
        var startSeconds = beforeUtcSeconds - (countBack + 5) * IntervalSeconds(normalizedInterval);
        if (_ensureHistory is not null)
        {
            try
            {
                await _ensureHistory(symbol, normalizedInterval, startSeconds, beforeUtcSeconds, sessionMode, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException)
            {
            }
        }

        var endExclusive = ChartBarMapper.UtcSecondsToNanoseconds(beforeUtcSeconds);
        var startInclusive = ChartBarMapper.UtcSecondsToNanoseconds(startSeconds);

        var bars = await LoadChartBarsAsync(
                symbol,
                normalizedInterval,
                sessionMode,
                startInclusive,
                endExclusive,
                countBack,
                cancellationToken)
            .ConfigureAwait(false);

        var hasMore = bars.Count >= countBack;
        long? nextBefore = bars.Count > 0 ? bars[0].TimeUtcSeconds : beforeUtcSeconds;
        return new
        {
            bars = bars.Select(SerializeBar).ToList(),
            hasMore,
            nextBefore,
        };
    }

    public IReadOnlyList<object> SearchSymbols(string query) =>
        SearchSymbols(query, SymbolSearchSourceMode.All);

    public IReadOnlyList<object> SearchSymbols(string query, SymbolSearchSourceMode sourceMode)
    {
        if (sourceMode == SymbolSearchSourceMode.Broker)
        {
            return [];
        }

        var matches = sourceMode == SymbolSearchSourceMode.Local
            ? []
            : _instruments.Search(query).ToList();
        if (_extraSearch is not null && sourceMode != SymbolSearchSourceMode.Broker)
        {
            foreach (var extra in _extraSearch(query))
            {
                if (matches.Any(e => string.Equals(e.Symbol, extra.Symbol, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                matches.Add(extra);
            }
        }

        if (_symbolSettings is not null && sourceMode != SymbolSearchSourceMode.Local)
        {
            foreach (var sym in _symbolSettings.List())
            {
                if (!string.IsNullOrWhiteSpace(query)
                    && !sym.Symbol.Contains(query, StringComparison.OrdinalIgnoreCase)
                    && (sym.DisplayName?.Contains(query, StringComparison.OrdinalIgnoreCase) != true))
                {
                    continue;
                }

                if (matches.Any(e => string.Equals(e.Symbol, sym.Symbol, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                matches.Add(new ChartSymbolEntry(
                    sym.Symbol,
                    sym.Exchange,
                    sym.DisplayName,
                    sym.TickSize,
                    sym.AssetClass.ToString().ToLowerInvariant()));
            }
        }

        return matches
            .Select(e =>
            {
                var active = ResolveActiveContractSummary(e.Symbol);
                var fromExtra = sourceMode == SymbolSearchSourceMode.Local;
                return (object)new
                {
                    symbol = e.Symbol,
                    exchange = e.Exchange,
                    name = e.Name,
                    assetClass = e.AssetClass,
                    isContinuous = active?.isContinuous ?? false,
                    activeContract = active?.activeContract,
                    rolloverHint = active?.rolloverHint,
                    source = fromExtra ? "local" : "built-in",
                    sourceLabel = fromExtra ? "本機" : "內建",
                };
            })
            .ToList();
    }

    private (bool isContinuous, string? activeContract, string? rolloverHint)? ResolveActiveContractSummary(string symbol)
    {
        if (_symbolSettings?.TryGet(symbol) is not { IsContinuous: true } def)
        {
            return null;
        }

        try
        {
            var resolution = _symbolSettings.CreateContinuousResolver(_catalog)
                .ResolveActiveContract(def, DateTimeOffset.UtcNow);
            var hint = $"{resolution.RolloverTradingDay:yyyy-MM-dd} {resolution.RolloverTime:HH:mm}";
            return (true, resolution.BrokerMarketDataSymbol ?? resolution.OutrightInstrumentId, hint);
        }
        catch (InvalidOperationException)
        {
            return (true, null, null);
        }
    }

    public object GetConfig(string defaultSymbol, string defaultExchange)
    {
        var tick = _symbolSettings?.TryGet(defaultSymbol)?.TickSize
            ?? _instruments.TryGetTickSize(defaultSymbol)
            ?? 1m;
        return new
        {
            defaultSymbol,
            defaultExchange,
            tickSize = tick,
        };
    }

    private async Task<IReadOnlyList<ChartBarDto>> LoadChartBarsAsync(
        string symbol,
        string interval,
        string session,
        UtcNanoseconds startInclusive,
        UtcNanoseconds endExclusive,
        int? countBack,
        CancellationToken cancellationToken)
    {
        try
        {
            var config = new BarDataSeriesConfig(symbol, interval, session);
            var bars = await _barLoader
                .LoadAsync(config, startInclusive, endExclusive, countBack, cancellationToken)
                .ConfigureAwait(false);
            return bars.Select(ChartBarMapper.ToDto).ToList();
        }
        catch (NotSupportedException)
        {
            return [];
        }
    }

    private static string NormalizeSession(string? session) =>
        string.IsNullOrWhiteSpace(session) ? "regular" : session.Trim().ToLowerInvariant();

    private static object SerializeBar(ChartBarDto dto) =>
        new
        {
            time = dto.TimeUtcSeconds,
            open = dto.Open,
            high = dto.High,
            low = dto.Low,
            close = dto.Close,
            volume = dto.Volume,
        };

    private static long IntervalSeconds(string interval) =>
        interval.Trim().ToLowerInvariant() switch
        {
            "1m" => 60,
            "3m" => 180,
            "5m" => 300,
            "15m" => 900,
            "30m" => 1800,
            "1h" or "60m" => 3600,
            "2h" => 7200,
            "4h" => 14_400,
            "1d" => 86_400,
            "1w" => 7 * 86_400,
            _ => 60,
        };

    private static long DefaultLookbackSeconds(string interval) =>
        ChartBarInterval.IsWeekly(interval) ? 400 * 86_400L : 7 * 86_400;
}