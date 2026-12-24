namespace QuantTrading.Charts;

using System.Globalization;
using System.Text.Json;
using QuantTrading.Application;
using QuantTrading.Charts.Settings;
using QuantTrading.DataCatalog;
using QuantTrading.Domain;

public sealed class ChartStrategyService
{
    private readonly DesktopSettingsService _settings;
    private readonly string _repoRoot;
    private readonly ChartTradingService? _trading;

    public ChartStrategyService(
        DesktopSettingsService settings,
        string repoRoot,
        ChartTradingService? trading = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _repoRoot = repoRoot ?? throw new ArgumentNullException(nameof(repoRoot));
        _trading = trading;
    }

    public const string DocumentName = "chart.strategies";

    public object GetBootstrapPayload()
    {
        var document = LoadDocument();
        return new
        {
            registeredStrategies = ChartStrategyCatalog.RegisteredStrategies,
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
        _settings.WriteDocument(DocumentName, ChartStrategyDocumentSerializer.Serialize(normalized));
        return normalized;
    }

    public async Task<object> RunBacktestForEntryAsync(string entryId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        var document = LoadDocument();
        var entry = document.Entries.FirstOrDefault(e => string.Equals(e.Id, entryId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Strategy entry '{entryId}' was not found.");

        var request = BuildBacktestRequest(entry);
        var catalog = LoadCatalogOptions();
        var backtest = new BacktestApplicationService(catalog);
        var result = await backtest.RunAsync(request, progress: null, cancellationToken).ConfigureAwait(false);
        var tradePoints = ChartTradePointBarAligner.AlignAndSort(
            ChartTradePointMapper.FromFills(
                result.Fills.Where(f => f.InstrumentId.Value.Equals(entry.InstrumentId, StringComparison.OrdinalIgnoreCase)),
                "backtest"),
            entry.BarType);

        entry.LastBacktest = new ChartStrategyBacktestSummary
        {
            Orders = result.Orders.Count,
            Fills = result.Fills.Count,
            RealizedPnL = result.RealizedPnL.Value,
            TotalFees = result.TotalFees.Value,
            RanAtUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            Warnings = result.Warnings,
        };
        entry.CachedTradePoints = tradePoints.ToList();
        SaveDocument(document);

        return new
        {
            entryId,
            summary = entry.LastBacktest,
            tradePoints,
            manifest = result.ReproducibilityManifest,
        };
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
            StrategyId = "limit-on-first-trade",
            StrategyParameters = new Dictionary<string, string>(StringComparer.Ordinal) { ["limit"] = "20000" },
            InstrumentId = instrumentId ?? "TX",
            BarType = "1m",
            Session = "regular",
        };
    }

    private ChartStrategyListDocument NormalizeDocument(ChartStrategyListDocument document)
    {
        document.Version = 1;
        document.Entries ??= [];
        foreach (var entry in document.Entries)
        {
            entry.StrategyParameters ??= new Dictionary<string, string>(StringComparer.Ordinal);
            entry.BarType = string.IsNullOrWhiteSpace(entry.BarType) ? "1m" : entry.BarType.Trim();
            entry.Session = string.IsNullOrWhiteSpace(entry.Session) ? "regular" : entry.Session.Trim();
            if (entry.LotSize <= 0)
            {
                entry.LotSize = 1;
            }
        }

        if (document.SelectedEntryId is not null
            && document.Entries.All(e => !string.Equals(e.Id, document.SelectedEntryId, StringComparison.Ordinal)))
        {
            document.SelectedEntryId = null;
        }

        return document;
    }

    private BacktestRequest BuildBacktestRequest(ChartStrategyEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.StartDateTaipei) || string.IsNullOrWhiteSpace(entry.EndDateTaipei))
        {
            throw new InvalidOperationException("Backtest start and end dates are required.");
        }

        var start = TaipeiDateToUtcNs(entry.StartDateTaipei, endOfDayExclusive: false);
        var end = TaipeiDateToUtcNs(entry.EndDateTaipei, endOfDayExclusive: true);
        if (end.Value <= start.Value)
        {
            throw new InvalidOperationException("Backtest end date must be on or after the start date.");
        }

        return new BacktestRequest
        {
            StrategyId = new StrategyId(entry.StrategyId),
            StrategyParameters = entry.StrategyParameters,
            Instruments = [new InstrumentId(entry.InstrumentId)],
            BarTypes = [ChartBarMapper.IntervalToBarType(entry.BarType)],
            StartInclusive = start,
            EndExclusive = end,
            InitialCapital = new Money(decimal.Parse(entry.InitialCapital, CultureInfo.InvariantCulture)),
            AccountCurrency = entry.AccountCurrency,
            FeeModelConfiguration = entry.FeeModelConfiguration,
            SlippageModelConfiguration = entry.SlippageModelConfiguration,
            FillModelConfiguration = entry.FillModelConfiguration,
            DataManifestVersion = entry.DataManifestVersion,
            RandomSeed = entry.RandomSeed,
        };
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