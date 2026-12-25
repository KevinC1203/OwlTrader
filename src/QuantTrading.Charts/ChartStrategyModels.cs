namespace QuantTrading.Charts;

using System.Text.Json;
using System.Text.Json.Serialization;
using QuantTrading.Backtest.Reporting;

public sealed class ChartStrategyListDocument
{
    public int Version { get; set; } = 2;

    public string? SelectedEntryId { get; set; }

    public List<ChartStrategyEntry> Entries { get; set; } = [];
}

public sealed class ChartReferenceDataConfig
{
    public string InstrumentId { get; set; } = string.Empty;

    public string BarType { get; set; } = "1m";

    public string Session { get; set; } = "regular";
}

public sealed class ChartVirtualPositionDto
{
    public int NetQuantity { get; set; }

    public decimal AvgEntryPrice { get; set; }

    public long? EntryTimestampNs { get; set; }

    public int EntryBarIndex { get; set; } = -1;

    public double StopLossPoints { get; set; }

    public double ProfitTargetPoints { get; set; }

    public double TrailingStopPoints { get; set; }

    public double PeakFavorablePrice { get; set; }

    public double TroughFavorablePrice { get; set; }

    public bool RestoredPositionPending { get; set; }
}

public sealed class ChartStrategyEntry
{
    public string Id { get; set; } = string.Empty;

    public string? DisplayName { get; set; }

    public string StrategyId { get; set; } = "sma-cross";

    public Dictionary<string, string> StrategyParameters { get; set; } = new(StringComparer.Ordinal);

    public string InstrumentId { get; set; } = "TX";

    public string BarType { get; set; } = "1m";

    public string Session { get; set; } = "regular";

    public string DataLoadMode { get; set; } = "dateRange";

    public int? MaxLoadedBars { get; set; }

    public int MaxBarsBack { get; set; } = 50;

    public List<ChartReferenceDataConfig> ReferenceSeries { get; set; } = [];

    public bool LiveTradingEnabled { get; set; }

    public string? AccountId { get; set; }

    public int LotSize { get; set; } = 1;

    public string StartDateTaipei { get; set; } = string.Empty;

    public string EndDateTaipei { get; set; } = string.Empty;

    public string InitialCapital { get; set; } = "1000000";

    public string AccountCurrency { get; set; } = "TWD";

    public decimal CommissionPerUnit { get; set; } = 50m;

    public decimal SlippagePerUnit { get; set; } = 200m;

    public decimal PointValueTwd { get; set; } = 200m;

    public string FeeModelConfiguration { get; set; } = "fees=0";

    public string SlippageModelConfiguration { get; set; } = "slippage=0";

    public string FillModelConfiguration { get; set; } = "slippage=1";

    public string DataManifestVersion { get; set; } = "mvp";

    public int? RandomSeed { get; set; }

    public bool ContinuousRolloverEnabled { get; set; } = true;

    public int RolloverDaysBeforeSettlement { get; set; }

    public string? ExecutionInstrumentId { get; set; }

    public decimal QuantityMultiplier { get; set; } = 1m;

    public string ExecutionMode { get; set; } = "aa";

    public bool VirtualPositionManagementEnabled { get; set; } = true;

    public ChartVirtualPositionDto? VirtualPosition { get; set; }

    public ChartStrategyBacktestSummary? LastBacktest { get; set; }

    public List<ChartTradePointDto>? CachedTradePoints { get; set; }

    public BacktestPerformanceReport? CachedBacktestReport { get; set; }

    public ChartStrategyOptimizationReportCache? CachedOptimizationReport { get; set; }
}

public sealed class ChartStrategyOptimizationReportCache
{
    public string Method { get; set; } = "exhaustive";

    public bool WalkForwardEnabled { get; set; }

    public long TotalCombinations { get; set; }

    public int EvaluatedCombinations { get; set; }

    public long ElapsedMs { get; set; }

    public string? RanAtUtc { get; set; }

    public List<ChartStrategyOptimizationResultRowDto> Results { get; set; } = [];

    public ChartStrategyWalkForwardReportDto? WalkForward { get; set; }
}

public sealed class ChartStrategyOptimizationResultRowDto
{
    public int Rank { get; set; }

    public Dictionary<string, string> Parameters { get; set; } = new(StringComparer.Ordinal);

    public decimal NetProfit { get; set; }

    public decimal TotalFees { get; set; }

    public int TradeCount { get; set; }

    public double WinRate { get; set; }

    public double ProfitFactor { get; set; }

    public decimal MaxDrawdown { get; set; }

    public double SharpeRatio { get; set; }

    public double ReturnOverMaxDrawdown { get; set; }
}

public sealed class ChartStrategyWalkForwardReportDto
{
    public List<ChartStrategyWalkForwardWindowDto> Windows { get; set; } = [];

    public decimal CombinedOosNetProfit { get; set; }

    public int CombinedOosTrades { get; set; }

    public decimal CombinedOosMaxDrawdown { get; set; }

    public double EfficiencyRatio { get; set; }
}

public sealed class ChartStrategyWalkForwardWindowDto
{
    public int Index { get; set; }

    public int IsStart { get; set; }

    public int IsEnd { get; set; }

    public int OosStart { get; set; }

    public int OosEnd { get; set; }

    public Dictionary<string, string> BestParameters { get; set; } = new(StringComparer.Ordinal);

    public decimal IsNetProfit { get; set; }

    public decimal OosNetProfit { get; set; }

    public int OosTradeCount { get; set; }

    public double OosWinRate { get; set; }

    public decimal OosMaxDrawdown { get; set; }
}

public sealed class ChartStrategyBacktestSummary
{
    public int Orders { get; set; }

    public int Fills { get; set; }

    public decimal RealizedPnL { get; set; }

    public decimal TotalFees { get; set; }

    public string? RanAtUtc { get; set; }

    public IReadOnlyList<string> Warnings { get; set; } = Array.Empty<string>();
}

public sealed record ChartStrategyParameterDto(
    string Name,
    string DisplayName,
    string Kind,
    string DefaultValue,
    double? Min,
    double? Max,
    double? Step);

public sealed record ChartRegisteredStrategyDto(
    string Id,
    string DisplayName,
    string Description,
    bool IsScript,
    string? SourceFile,
    IReadOnlyList<ChartStrategyParameterDto> Parameters);

public static class ChartStrategyDocumentSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = null,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static ChartStrategyListDocument Parse(string json) =>
        JsonSerializer.Deserialize<ChartStrategyListDocument>(json, Options)
        ?? new ChartStrategyListDocument();

    public static string Serialize(ChartStrategyListDocument document) =>
        JsonSerializer.Serialize(document, Options);
}