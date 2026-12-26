namespace QuantTrading.Charts;

using System.Globalization;
using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Backtest.Portfolio;
using QuantTrading.DataCatalog;
using QuantTrading.Domain;
using QuantTrading.Charts.Settings;
using QuantTrading.Strategy;
using QuantTrading.TradingCalendar;

public sealed class ChartPortfolioBacktestService
{
    private readonly StrategyCatalog _catalog;
    private readonly ParquetDataCatalog _dataCatalog;
    private readonly SymbolSettingsStore? _symbolSettings;
    private readonly string? _repoRoot;

    public ChartPortfolioBacktestService(
        StrategyCatalog catalog,
        ParquetDataCatalog dataCatalog,
        SymbolSettingsStore? symbolSettings = null,
        string? repoRoot = null)
    {
        _catalog = catalog;
        _dataCatalog = dataCatalog;
        _symbolSettings = symbolSettings;
        _repoRoot = repoRoot;
    }

    public async Task<PortfolioBacktestReport> RunAsync(
        ChartPortfolioBacktestApiRequest request,
        CancellationToken cancellationToken)
    {
        var holidays = _repoRoot is null
            ? null
            : TaifexHolidayConfig.LoadForRepository(_repoRoot);
        var loader = new BarHistoricalLoader(
            _dataCatalog,
            holidays,
            _symbolSettings is null ? null : _symbolSettings.TryGet,
            _symbolSettings?.CreateContinuousResolver(_dataCatalog),
            _symbolSettings?.CreateCanonicalMapper(),
            _symbolSettings is null
                ? null
                : (sym, asOf) => _symbolSettings.TryResolveFrontMonthOutright(sym, asOf),
            _symbolSettings is null ? null : _symbolSettings.TryResolveBarStorageSlot);
        var service = new PortfolioBacktestService(
            loader,
            (id, parameters) => _catalog.Create(id, new Dictionary<string, string>(parameters, StringComparer.Ordinal)));

        var legs = request.Runs.Select(run => MapLeg(run)).ToList();
        return await service.RunAsync(legs, cancellationToken).ConfigureAwait(false);
    }

    private PortfolioBacktestLegRequest MapLeg(ChartPortfolioRunApiRequest run)
    {
        var start = ParseNs(run.StartInclusiveUtc, 0);
        var end = ParseNs(run.EndExclusiveUtc, long.MaxValue);
        return new PortfolioBacktestLegRequest
        {
            Label = run.Label ?? run.StrategyId,
            StrategyId = run.StrategyId,
            StrategyParameters = run.Parameters ?? new Dictionary<string, string>(StringComparer.Ordinal),
            InstrumentId = run.InstrumentId,
            BarType = run.BarType ?? "1m",
            Session = run.Session ?? "all",
            MaxBarsBack = run.MaxBarsBack ?? 50,
            CapitalAllocationTwd = run.CapitalAllocationTwd ?? 1_000_000m,
            CommissionPerUnit = run.CommissionPerUnit,
            SlippagePerUnit = run.SlippagePerUnit,
            PointValueTwd = SymbolSettingsExecutionHelper.ResolveBigPointValue(
                _symbolSettings,
                run.InstrumentId,
                run.PointValueTwd ?? 200m),
            LotSize = run.LotSize ?? 1,
            ExecutionInstrumentId = SymbolSettingsExecutionHelper.TryResolveExecutableInstrumentId(
                _symbolSettings,
                run.InstrumentId,
                DateTimeOffset.UtcNow,
                metricsCatalog: _dataCatalog) ?? run.ExecutionInstrumentId,
            StartInclusive = new UtcNanoseconds(start),
            EndExclusive = new UtcNanoseconds(end),
        };
    }

    private static long ParseNs(string? value, long fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ns))
        {
            return ns;
        }

        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
        {
            return dto.ToUnixTimeMilliseconds() * 1_000_000L;
        }

        return fallback;
    }
}

public sealed class ChartPortfolioBacktestApiRequest
{
    public List<ChartPortfolioRunApiRequest> Runs { get; set; } = [];
}

public sealed class ChartPortfolioRunApiRequest
{
    public string? Label { get; set; }

    public required string StrategyId { get; set; }

    public Dictionary<string, string>? Parameters { get; set; }

    public required string InstrumentId { get; set; }

    public string? BarType { get; set; }

    public string? Session { get; set; }

    public int? MaxBarsBack { get; set; }

    public decimal? CapitalAllocationTwd { get; set; }

    public decimal CommissionPerUnit { get; set; }

    public decimal SlippagePerUnit { get; set; }

    public decimal? PointValueTwd { get; set; }

    public int? LotSize { get; set; }

    public string? ExecutionInstrumentId { get; set; }

    public string? StartInclusiveUtc { get; set; }

    public string? EndExclusiveUtc { get; set; }
}