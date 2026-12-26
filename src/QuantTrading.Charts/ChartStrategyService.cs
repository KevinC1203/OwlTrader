namespace QuantTrading.Charts;

using System.Globalization;
using QuantTrading.Abstractions;
using QuantTrading.Application;
using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Backtest.BarMode;
using QuantTrading.Backtest.Reporting;
using QuantTrading.Charts.Settings;
using QuantTrading.DataCatalog;
using QuantTrading.Domain;
using QuantTrading.Strategy;
using QuantTrading.TradingCalendar;

public sealed class ChartStrategyService
{
    private readonly DesktopSettingsService _settings;
    private readonly string _repoRoot;
    private readonly ChartTradingService? _trading;
    private readonly StrategyCatalog _catalog;
    private readonly ParquetDataCatalog _dataCatalog;
    private readonly SymbolSettingsStore? _symbolSettings;

    public ChartStrategyService(
        DesktopSettingsService settings,
        string repoRoot,
        IDataCatalog catalog,
        StrategyCatalog strategyCatalog,
        ChartTradingService? trading = null,
        SymbolSettingsStore? symbolSettings = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _repoRoot = repoRoot ?? throw new ArgumentNullException(nameof(repoRoot));
        _dataCatalog = catalog as ParquetDataCatalog ?? new ParquetDataCatalog(LoadCatalogOptions());
        _catalog = strategyCatalog;
        _trading = trading;
        _symbolSettings = symbolSettings;
    }

    public const string DocumentName = "chart.strategies";

    public BarHistoricalLoader CreateBarHistoricalLoader()
    {
        var holidays = TaifexHolidayConfig.LoadForRepository(_repoRoot);
        return new BarHistoricalLoader(
            _dataCatalog,
            holidays,
            _symbolSettings is null ? null : _symbolSettings.TryGet,
            _symbolSettings?.CreateContinuousResolver(_dataCatalog),
            _symbolSettings?.CreateCanonicalMapper(),
            _symbolSettings is null
                ? null
                : (sym, asOf) => _symbolSettings.TryResolveFrontMonthOutright(sym, asOf),
            _symbolSettings is null ? null : _symbolSettings.TryResolveBarStorageSlot);
    }

    public decimal ResolvePointValueTwd(ChartStrategyEntry entry) =>
        SymbolSettingsExecutionHelper.ResolveBigPointValue(_symbolSettings, entry.InstrumentId, entry.PointValueTwd);

    public string ResolveExecutionInstrumentId(ChartStrategyEntry entry)
    {
        var execSymbol = string.IsNullOrWhiteSpace(entry.ExecutionInstrumentId)
            ? entry.InstrumentId
            : entry.ExecutionInstrumentId;
        var resolved = SymbolSettingsExecutionHelper.TryResolveExecutableInstrumentId(
            _symbolSettings,
            entry.InstrumentId,
            DateTimeOffset.UtcNow,
            metricsCatalog: _dataCatalog);
        return resolved ?? execSymbol;
    }

    public object GetBootstrapPayload()
    {
        var document = LoadDocument();
        return new
        {
            registeredStrategies = ChartStrategyCatalogBridge.FromCatalog(_catalog),
            document,
        };
    }

    public ChartStrategyListDocument LoadDocument()
    {
        try
        {
            var json = _settings.ReadDocument(DocumentName);
            return NormalizeDocument(ChartStrategyDocumentSerializer.Parse(json));
        }
        catch (FileNotFoundException)
        {
            return NormalizeDocument(new ChartStrategyListDocument());
        }
    }

    public ChartStrategyListDocument SaveDocument(ChartStrategyListDocument document)
    {
        var normalized = NormalizeDocument(document);
        WriteDocumentAtomic(ChartStrategyDocumentSerializer.Serialize(normalized));
        return normalized;
    }

    public void WriteDocumentAtomic(string json)
    {
        var path = _settings.Layout.ResolveDocumentPath(DocumentName);
        AtomicFileWriter.WriteAllText(path, json);
    }

    public async Task<object> RunBacktestForEntryAsync(string entryId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        var document = LoadDocument();
        var entry = document.Entries.FirstOrDefault(e => string.Equals(e.Id, entryId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Strategy entry '{entryId}' was not found.");

        var strategy = _catalog.Create(entry.StrategyId, entry.StrategyParameters)
            ?? throw new InvalidOperationException($"Strategy '{entry.StrategyId}' was not found.");

        strategy.MaxBarsBack = entry.MaxBarsBack;

        var (start, end) = ResolveTimeRange(entry);
        var (barResult, report, tradePoints) = await RunBacktestCoreAsync(entry, strategy, start, end, cancellationToken)
            .ConfigureAwait(false);

        entry.LastBacktest = new ChartStrategyBacktestSummary
        {
            Orders = barResult.Fills.Count,
            Fills = barResult.Fills.Count,
            RealizedPnL = barResult.RealizedPnL,
            TotalFees = barResult.TotalFees,
            RanAtUtc = report.Header.GeneratedAtUtc,
            Warnings = barResult.Warnings,
        };
        entry.CachedTradePoints = tradePoints.ToList();
        entry.CachedBacktestReport = report;
        SaveDocument(document);

        return new
        {
            entryId,
            summary = entry.LastBacktest,
            tradePoints,
            report,
        };
    }

    public async Task<BacktestPerformanceReport> GetBacktestReportForEntryAsync(
        string entryId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        var document = LoadDocument();
        var entry = document.Entries.FirstOrDefault(e => string.Equals(e.Id, entryId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Strategy entry '{entryId}' was not found.");

        if (entry.CachedBacktestReport is not null)
        {
            return entry.CachedBacktestReport;
        }

        await RunBacktestForEntryAsync(entryId, cancellationToken).ConfigureAwait(false);
        document = LoadDocument();
        entry = document.Entries.FirstOrDefault(e => string.Equals(e.Id, entryId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Strategy entry '{entryId}' was not found.");

        return entry.CachedBacktestReport
            ?? throw new InvalidOperationException("Backtest report was not produced.");
    }

    public ChartStrategyOptimizationReportCache? GetOptimizationReportForEntry(string entryId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        var document = LoadDocument();
        var entry = document.Entries.FirstOrDefault(e => string.Equals(e.Id, entryId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Strategy entry '{entryId}' was not found.");
        return entry.CachedOptimizationReport;
    }

    public ChartStrategyOptimizationReportCache SaveOptimizationReport(
        string entryId,
        ChartStrategyOptimizationReportCache cache)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        var document = LoadDocument();
        var entry = document.Entries.FirstOrDefault(e => string.Equals(e.Id, entryId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Strategy entry '{entryId}' was not found.");
        entry.CachedOptimizationReport = cache;
        SaveDocument(document);
        return cache;
    }

    private async Task<(BarModeBacktestResult Result, BacktestPerformanceReport Report, IReadOnlyList<ChartTradePointDto> TradePoints)>
        RunBacktestCoreAsync(
            ChartStrategyEntry entry,
            StrategyBase strategy,
            UtcNanoseconds start,
            UtcNanoseconds end,
            CancellationToken cancellationToken)
    {
        var loader = CreateBarHistoricalLoader();
        var engine = new BarModeStrategyBacktestEngine(loader);
        var reference = entry.ReferenceSeries.Select(r => new BarDataSeriesConfig(r.InstrumentId, r.BarType, r.Session)).ToList();
        var execSymbol = ResolveExecutionInstrumentId(entry);
        var data1Config = new BarDataSeriesConfig(entry.InstrumentId, entry.BarType, entry.Session);
        var seriesConfigs = new List<BarDataSeriesConfig> { data1Config };
        seriesConfigs.AddRange(reference);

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
        var pointValue = ResolvePointValueTwd(entry);

        var request = new BarModeBacktestRequest
        {
            Strategy = strategy,
            Data1 = data1Config,
            ReferenceSeries = reference,
            StartInclusive = start,
            EndExclusive = end,
            MaxLoadedBars = string.Equals(entry.DataLoadMode, "barCount", StringComparison.OrdinalIgnoreCase)
                ? entry.MaxLoadedBars
                : null,
            InitialCapital = initialCapital,
            CommissionPerUnit = entry.CommissionPerUnit,
            SlippagePerUnit = entry.SlippagePerUnit,
            PointValueTwd = pointValue,
            DefaultOrderQuantity = entry.LotSize,
            InstrumentIdForFills = execSymbol,
        };

        var barResult = engine.RunWithLoadedSeries(request, loaded);
        var generatedAt = DateTimeOffset.UtcNow;
        var report = BacktestPerformanceReportCalculator.Compute(
            barResult,
            loaded[0],
            new BacktestPerformanceReportCalculator.ComputeContext(
                entry.DisplayName ?? entry.StrategyId,
                entry.StrategyId,
                entry.InstrumentId,
                entry.BarType,
                entry.Session,
                entry.StartDateTaipei,
                entry.EndDateTaipei,
                initialCapital,
                pointValue,
                entry.CommissionPerUnit,
                entry.SlippagePerUnit,
                generatedAt));

        var tradePoints = ChartTradePointBarAligner.AlignAndSort(
            ChartTradePointMapper.FromFills(barResult.Fills, "backtest"),
            entry.BarType);
        return (barResult, report, tradePoints);
    }

    public async Task<IReadOnlyList<ChartTradePointDto>> GetSignalsForEntryAsync(
        string entryId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        var document = LoadDocument();
        var entry = document.Entries.FirstOrDefault(e => string.Equals(e.Id, entryId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Strategy entry '{entryId}' was not found.");

        var points = new List<ChartTradePointDto>(entry.CachedTradePoints ?? []);
        if (entry.LiveTradingEnabled && _trading is not null && !string.IsNullOrWhiteSpace(entry.AccountId))
        {
            var account = new AccountId(entry.AccountId);
            var snapshot = await _trading.GetSnapshotAsync(account, cancellationToken).ConfigureAwait(false);
            var livePoints = ChartTradePointMapper.FromChartFills(snapshot.Fills, entry.InstrumentId, "live");
            points.AddRange(livePoints);
        }

        return ChartTradePointBarAligner.AlignAndSort(points, entry.BarType);
    }

    public static ChartStrategyEntry CreateDefaultEntry(string? instrumentId = "TX")
    {
        var id = Guid.NewGuid().ToString("N");
        return new ChartStrategyEntry
        {
            Id = id,
            DisplayName = $"策略 {id[..6]}",
            StrategyId = "sma-cross",
            StrategyParameters = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["FastLength"] = "10",
                ["SlowLength"] = "30",
            },
            InstrumentId = instrumentId ?? "TX",
            BarType = "5m",
            Session = "regular",
            MaxBarsBack = 50,
        };
    }

    private ChartStrategyListDocument NormalizeDocument(ChartStrategyListDocument document)
    {
        document.Version = 2;
        document.Entries ??= [];
        foreach (var entry in document.Entries)
        {
            entry.StrategyParameters ??= new Dictionary<string, string>(StringComparer.Ordinal);
            entry.ReferenceSeries ??= [];
            entry.BarType = string.IsNullOrWhiteSpace(entry.BarType) ? "1m" : entry.BarType.Trim();
            entry.Session = string.IsNullOrWhiteSpace(entry.Session) ? "regular" : entry.Session.Trim();
            if (entry.LotSize <= 0)
            {
                entry.LotSize = 1;
            }

            if (entry.MaxBarsBack <= 0)
            {
                entry.MaxBarsBack = 50;
            }

            entry.VirtualPosition ??= new ChartVirtualPositionDto();
        }

        if (document.SelectedEntryId is not null
            && document.Entries.All(e => !string.Equals(e.Id, document.SelectedEntryId, StringComparison.Ordinal)))
        {
            document.SelectedEntryId = null;
        }

        return document;
    }

    private (UtcNanoseconds Start, UtcNanoseconds End) ResolveTimeRange(ChartStrategyEntry entry)
    {
        if (string.Equals(entry.DataLoadMode, "barCount", StringComparison.OrdinalIgnoreCase))
        {
            var end = new UtcNanoseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L);
            var start = new UtcNanoseconds(end.Value - (long)TimeSpan.FromDays(180).TotalMilliseconds * 1_000_000L);
            return (start, end);
        }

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

    private DataCatalogOptions LoadCatalogOptions()
    {
        DesktopSettingsValidation.ValidateCatalogFile(_settings.Layout.CatalogPath);
        return CatalogImportApplicationService.LoadCatalogOptions(_settings.Layout.CatalogPath, _repoRoot);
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