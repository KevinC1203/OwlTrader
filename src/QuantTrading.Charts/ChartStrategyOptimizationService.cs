namespace QuantTrading.Charts;

using System.Globalization;
using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Backtest.BarMode;
using QuantTrading.Backtest.Optimization;
using QuantTrading.DataCatalog;
using QuantTrading.Domain;
using QuantTrading.Strategy;

public sealed class ChartStrategyOptimizationService
{
    private readonly ChartStrategyService _strategies;
    private readonly StrategyCatalog _catalog;
    private readonly ParquetDataCatalog _dataCatalog;

    public ChartStrategyOptimizationService(
        ChartStrategyService strategies,
        StrategyCatalog catalog,
        ParquetDataCatalog dataCatalog)
    {
        _strategies = strategies;
        _catalog = catalog;
        _dataCatalog = dataCatalog;
    }

    public async Task<object> OptimizeEntryAsync(
        string entryId,
        ChartStrategyOptimizeApiRequest apiRequest,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        var document = _strategies.LoadDocument();
        var entry = document.Entries.FirstOrDefault(e => string.Equals(e.Id, entryId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Strategy entry '{entryId}' was not found.");

        var domainRequest = ChartStrategyOptimizationMapper.ToDomain(apiRequest);
        var baseline = new Dictionary<string, string>(entry.StrategyParameters, StringComparer.Ordinal);
        foreach (var range in domainRequest.ParameterRanges.Where(static r => !r.Enabled))
        {
            if (baseline.TryGetValue(range.Name, out var current))
            {
                baseline[range.Name] = current;
            }
        }

        var (start, end) = ResolveTimeRange(entry);
        var loader = new BarHistoricalLoader(_dataCatalog);
        var seriesConfigs = new List<BarDataSeriesConfig> { new(entry.InstrumentId, entry.BarType, entry.Session) };
        seriesConfigs.AddRange(entry.ReferenceSeries.Select(r => new BarDataSeriesConfig(r.InstrumentId, r.BarType, r.Session)));

        var loaded = new List<IReadOnlyList<Bar>>();
        foreach (var cfg in seriesConfigs)
        {
            loaded.Add(await loader.LoadAsync(
                cfg,
                start,
                end,
                string.Equals(entry.DataLoadMode, "barCount", StringComparison.OrdinalIgnoreCase) ? entry.MaxLoadedBars : null,
                cancellationToken).ConfigureAwait(false));
        }

        var initialCapital = decimal.Parse(entry.InitialCapital, CultureInfo.InvariantCulture);
        var execSymbol = string.IsNullOrWhiteSpace(entry.ExecutionInstrumentId) ? entry.InstrumentId : entry.ExecutionInstrumentId;
        var template = new BarModeBacktestRequest
        {
            Strategy = _catalog.Create(entry.StrategyId, baseline)
                ?? throw new InvalidOperationException($"Strategy '{entry.StrategyId}' was not found."),
            Data1 = seriesConfigs[0],
            ReferenceSeries = seriesConfigs.Skip(1).ToList(),
            StartInclusive = start,
            EndExclusive = end,
            MaxLoadedBars = string.Equals(entry.DataLoadMode, "barCount", StringComparison.OrdinalIgnoreCase)
                ? entry.MaxLoadedBars
                : null,
            InitialCapital = initialCapital,
            CommissionPerUnit = entry.CommissionPerUnit,
            SlippagePerUnit = entry.SlippagePerUnit,
            PointValueTwd = entry.PointValueTwd,
            DefaultOrderQuantity = entry.LotSize,
            InstrumentIdForFills = execSymbol,
        };

        template.Strategy.MaxBarsBack = entry.MaxBarsBack;

        var engine = new BarModeStrategyBacktestEngine(loader);
        var runner = new BarModeOptimizationRunner(
            engine,
            template,
            parameters =>
            {
                var strategy = _catalog.Create(entry.StrategyId, parameters)
                    ?? throw new InvalidOperationException($"Strategy '{entry.StrategyId}' was not found.");
                strategy.MaxBarsBack = entry.MaxBarsBack;
                return strategy;
            },
            initialCapital)
        {
            LoadedSeries = loaded,
        };

        var result = BarModeOptimizationOrchestrator.Run(domainRequest, runner, baseline);
        var cache = ToReportCache(apiRequest, result);
        _strategies.SaveOptimizationReport(entryId, cache);
        return ToApiPayload(result);
    }

    internal static ChartStrategyOptimizationReportCache ToReportCache(
        ChartStrategyOptimizeApiRequest apiRequest,
        BarModeOptimizationRunResult result)
    {
        var method = apiRequest.WalkForward.Enabled
            ? "walkForward"
            : string.Equals(apiRequest.Method, "genetic", StringComparison.OrdinalIgnoreCase)
                ? "genetic"
                : "exhaustive";

        return new ChartStrategyOptimizationReportCache
        {
            Method = method,
            WalkForwardEnabled = apiRequest.WalkForward.Enabled,
            TotalCombinations = result.TotalCombinations,
            EvaluatedCombinations = result.EvaluatedCombinations,
            ElapsedMs = result.ElapsedMs,
            RanAtUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            Results = result.Results.Select(static r => new ChartStrategyOptimizationResultRowDto
            {
                Rank = r.Rank,
                Parameters = new Dictionary<string, string>(r.Parameters, StringComparer.Ordinal),
                NetProfit = r.NetProfit,
                TotalFees = r.TotalFees,
                TradeCount = r.TradeCount,
                WinRate = r.WinRate,
                ProfitFactor = r.ProfitFactor,
                MaxDrawdown = r.MaxDrawdown,
                SharpeRatio = r.SharpeRatio,
                ReturnOverMaxDrawdown = r.ReturnOverMaxDrawdown,
            }).ToList(),
            WalkForward = result.WalkForward is null
                ? null
                : new ChartStrategyWalkForwardReportDto
                {
                    CombinedOosNetProfit = result.WalkForward.CombinedOosNetProfit,
                    CombinedOosTrades = result.WalkForward.CombinedOosTrades,
                    CombinedOosMaxDrawdown = result.WalkForward.CombinedOosMaxDrawdown,
                    EfficiencyRatio = result.WalkForward.EfficiencyRatio,
                    Windows = result.WalkForward.Windows.Select(static w => new ChartStrategyWalkForwardWindowDto
                    {
                        Index = w.Index,
                        IsStart = w.IsStart,
                        IsEnd = w.IsEnd,
                        OosStart = w.OosStart,
                        OosEnd = w.OosEnd,
                        BestParameters = new Dictionary<string, string>(w.BestParameters, StringComparer.Ordinal),
                        IsNetProfit = w.IsNetProfit,
                        OosNetProfit = w.OosNetProfit,
                        OosTradeCount = w.OosTradeCount,
                        OosWinRate = w.OosWinRate,
                        OosMaxDrawdown = w.OosMaxDrawdown,
                    }).ToList(),
                },
        };
    }

    private static object ToApiPayload(BarModeOptimizationRunResult result) =>
        new
        {
            totalCombinations = result.TotalCombinations,
            evaluatedCombinations = result.EvaluatedCombinations,
            elapsedMs = result.ElapsedMs,
            results = result.Results.Select(static r => new
            {
                rank = r.Rank,
                parameters = r.Parameters,
                netProfit = r.NetProfit,
                totalFees = r.TotalFees,
                tradeCount = r.TradeCount,
                winRate = r.WinRate,
                profitFactor = r.ProfitFactor,
                maxDrawdown = r.MaxDrawdown,
                sharpeRatio = r.SharpeRatio,
                returnOverMaxDrawdown = r.ReturnOverMaxDrawdown,
            }),
            walkForward = result.WalkForward is null
                ? null
                : new
                {
                    windows = result.WalkForward.Windows.Select(static w => new
                    {
                        index = w.Index,
                        isStart = w.IsStart,
                        isEnd = w.IsEnd,
                        oosStart = w.OosStart,
                        oosEnd = w.OosEnd,
                        bestParameters = w.BestParameters,
                        isNetProfit = w.IsNetProfit,
                        oosNetProfit = w.OosNetProfit,
                        oosTradeCount = w.OosTradeCount,
                        oosWinRate = w.OosWinRate,
                        oosMaxDrawdown = w.OosMaxDrawdown,
                    }),
                    combinedOosNetProfit = result.WalkForward.CombinedOosNetProfit,
                    combinedOosTrades = result.WalkForward.CombinedOosTrades,
                    combinedOosMaxDrawdown = result.WalkForward.CombinedOosMaxDrawdown,
                    efficiencyRatio = result.WalkForward.EfficiencyRatio,
                },
        };

    private static (UtcNanoseconds Start, UtcNanoseconds End) ResolveTimeRange(ChartStrategyEntry entry) =>
        entry switch
        {
            _ when string.Equals(entry.DataLoadMode, "barCount", StringComparison.OrdinalIgnoreCase) =>
                ResolveBarCountRange(),
            _ => ResolveDateRange(entry),
        };

    private static (UtcNanoseconds, UtcNanoseconds) ResolveBarCountRange()
    {
        var end = new UtcNanoseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L);
        var start = new UtcNanoseconds(end.Value - (long)TimeSpan.FromDays(180).TotalMilliseconds * 1_000_000L);
        return (start, end);
    }

    private static (UtcNanoseconds, UtcNanoseconds) ResolveDateRange(ChartStrategyEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.StartDateTaipei) || string.IsNullOrWhiteSpace(entry.EndDateTaipei))
        {
            throw new InvalidOperationException("Backtest start and end dates are required for date-range mode.");
        }

        var startNs = TaipeiDateToUtcNs(entry.StartDateTaipei, endOfDayExclusive: false);
        var endNs = TaipeiDateToUtcNs(entry.EndDateTaipei, endOfDayExclusive: true);
        if (endNs.Value <= startNs.Value)
        {
            throw new InvalidOperationException("Backtest end date must be on or after the start date.");
        }

        return (startNs, endNs);
    }

    private static UtcNanoseconds TaipeiDateToUtcNs(string date, bool endOfDayExclusive)
    {
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            throw new InvalidOperationException($"Date '{date}' must be yyyy-MM-dd in Asia/Taipei.");
        }

        var local = endOfDayExclusive
            ? day.AddDays(1).ToDateTime(TimeOnly.MinValue)
            : day.ToDateTime(TimeOnly.MinValue);
        var tz = TimeZoneInfo.FindSystemTimeZoneById(
            OperatingSystem.IsWindows() ? "Taipei Standard Time" : "Asia/Taipei");
        var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), tz);
        var ns = new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
        return new UtcNanoseconds(ns);
    }
}