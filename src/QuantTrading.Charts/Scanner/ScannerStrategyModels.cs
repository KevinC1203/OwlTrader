namespace QuantTrading.Charts.Scanner;

using QuantTrading.Strategy;

public sealed class ScannerStrategyDocument
{
    public int Version { get; set; } = 1;

    public string? SelectedEntryId { get; set; }

    public List<ScannerStrategyEntry> Entries { get; set; } = [];
}

public sealed class ScannerUniverseFilterDto
{
    public List<string> ProductPrefixes { get; set; } = [];

    public List<string> ExplicitSymbols { get; set; } = [];

    public string? MinNearExpiry { get; set; }

    public string? MaxFarExpiry { get; set; }

    public bool SpreadsOnly { get; set; } = true;
}

public sealed class ScannerRiskLimitsDto
{
    public int MaxWorkingOrders { get; set; } = 20;

    public int MaxTotalOpenLots { get; set; } = 10;

    public int MaxOrdersPerSecond { get; set; } = 5;

    public decimal MaxDailyLossTwd { get; set; } = 50_000m;
}

public sealed class ScannerStrategyEntry
{
    public string Id { get; set; } = string.Empty;

    public string? DisplayName { get; set; }

    public string StrategyId { get; set; } = "calendar-spread-scanner";

    public string StrategyKind { get; set; } = "MultiSymbolScanner";

    public string ExecutionMode { get; set; } = "sim";

    public string? AccountId { get; set; }

    public bool Enabled { get; set; }

    public string UniverseSource { get; set; } = "taifex-all-calendar-spreads";

    public ScannerUniverseFilterDto UniverseFilter { get; set; } = new();

    public bool SubscribeBooks { get; set; } = true;

    public bool SubscribeTrades { get; set; } = true;

    public int TimerIntervalMs { get; set; } = 1000;

    public decimal PointValueTwd { get; set; } = 200m;

    public decimal FeePerLotTwd { get; set; } = 50m;

    public Dictionary<string, string> StrategyParameters { get; set; } = new(StringComparer.Ordinal);

    public ScannerRiskLimitsDto RiskLimits { get; set; } = new();

    public Dictionary<string, string> CustomState { get; set; } = new(StringComparer.Ordinal);
}

public sealed record ScannerColumnDto(string Key, string Label, string Align = "right");

public sealed class ScannerKpiSummaryDto
{
    public int MonitoredSymbols { get; set; }

    public int ActiveSignals { get; set; }

    public int WorkingOrders { get; set; }

    public int OpenPositions { get; set; }

    public int TotalOpenLots { get; set; }

    public int FaultedSymbols { get; set; }

    public decimal RealizedPnL { get; set; }

    public decimal UnrealizedPnL { get; set; }

    public decimal TotalPnL => RealizedPnL + UnrealizedPnL;

    public long TotalQuotesProcessed { get; set; }

    public long TotalTradesProcessed { get; set; }

    public double AvgCallbackMicros { get; set; }
}

public sealed class ScannerRowSnapshotDto
{
    public required string Symbol { get; init; }

    public string? NearLeg { get; init; }

    public string? FarLeg { get; init; }

    public decimal? Bid1 { get; init; }

    public decimal? Bid1Qty { get; init; }

    public decimal? Ask1 { get; init; }

    public decimal? Ask1Qty { get; init; }

    public decimal? LastPrice { get; init; }

    public decimal? LastQty { get; init; }

    public decimal? SpreadWidth { get; init; }

    public string SignalState { get; init; } = nameof(ScannerSignalState.Idle);

    public string SignalReason { get; init; } = string.Empty;

    public int PositionQty { get; init; }

    public decimal AvgEntryPrice { get; init; }

    public int WorkingOrderCount { get; init; }

    public decimal RealizedPnL { get; init; }

    public decimal UnrealizedPnL { get; init; }

    public IReadOnlyDictionary<string, string> CustomColumns { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    public long UpdatedAtMs { get; init; }
}

public sealed record ScannerOrderBookLevelDto(decimal Price, decimal Size);

public sealed class ScannerOrderSnapshotDto
{
    public required string ClientOrderId { get; init; }

    public required string OrderId { get; init; }

    public required string Symbol { get; init; }

    public required string Side { get; init; }

    public decimal? LimitPrice { get; init; }

    public decimal Quantity { get; init; }

    public decimal FilledQuantity { get; init; }

    public required string TimeInForce { get; init; }

    public required string Status { get; init; }

    public bool IsSpreadOrder { get; init; }

    public string? SecondLegSymbol { get; init; }

    public string? SecondLegSide { get; init; }

    public string? Reason { get; init; }

    public long UpdatedAtMs { get; init; }
}

public sealed class ScannerFillSnapshotDto
{
    public required string FillId { get; init; }

    public required string OrderId { get; init; }

    public required string ClientOrderId { get; init; }

    public required string Symbol { get; init; }

    public required string Side { get; init; }

    public decimal Price { get; init; }

    public decimal Quantity { get; init; }

    public decimal Commission { get; init; }

    public long TimestampMs { get; init; }
}

public sealed record ScannerLogEntryDto(
    long TimestampMs,
    string Level,
    string? Symbol,
    string Message);

public sealed class ScannerSymbolDetailDto
{
    public required string Symbol { get; init; }

    public string? NearLeg { get; init; }

    public string? FarLeg { get; init; }

    public IReadOnlyList<ScannerOrderBookLevelDto> Bids { get; init; } = [];

    public IReadOnlyList<ScannerOrderBookLevelDto> Asks { get; init; } = [];

    public decimal? LastPrice { get; init; }

    public decimal? LastQty { get; init; }

    public ScannerSymbolPosition Position { get; init; } = ScannerSymbolPosition.Flat;

    public IReadOnlyList<ScannerOrderSnapshotDto> WorkingOrders { get; init; } = [];

    public IReadOnlyList<ScannerFillSnapshotDto> RecentFills { get; init; } = [];

    public IReadOnlyList<ScannerLogEntryDto> Events { get; init; } = [];

    public long UpdatedAtMs { get; init; }
}

public sealed class ScannerRunnerSnapshotDto
{
    public required string EntryId { get; init; }

    public required string StrategyId { get; init; }

    public required string ExecutionMode { get; init; }

    public required string State { get; init; }

    public string? LastError { get; init; }

    public required ScannerKpiSummaryDto Kpi { get; init; }

    public IReadOnlyList<ScannerColumnDto> Columns { get; init; } = [];

    public IReadOnlyList<ScannerRowSnapshotDto> Rows { get; init; } = [];

    public IReadOnlyList<ScannerLogEntryDto> RecentLogs { get; init; } = [];

    public long CapturedAtMs { get; init; }
}

public sealed class ScannerStreamPatchDto
{
    public required string EntryId { get; init; }

    public required string State { get; init; }

    public string? LastError { get; init; }

    public required ScannerKpiSummaryDto Kpi { get; init; }

    public IReadOnlyList<ScannerRowSnapshotDto> UpdatedRows { get; init; } = [];

    public IReadOnlyList<ScannerLogEntryDto> Logs { get; init; } = [];

    public long TimestampMs { get; init; }
}
