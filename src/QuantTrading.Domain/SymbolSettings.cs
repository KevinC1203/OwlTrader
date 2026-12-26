namespace QuantTrading.Domain;

public enum SymbolAssetClass
{
    Futures = 0,
    Stock = 1,
    Option = 2,
}

public enum ContinuousBackAdjustmentMode
{
    None = 0,
    Difference = 1,
    Ratio = 2,
}

/// <summary>MultiCharts Custom Futures rollover mode (legacy preserves TAIFEX / REQ-006 presets).</summary>
public enum CustomFuturesRolloverMode
{
    Legacy = 0,
    Time = 1,
    Event = 2,
}

public enum CustomFuturesEventMetric
{
    Volume = 0,
    OpenInterest = 1,
    OpenInterestOrVolume = 2,
    OpenInterestAndVolume = 3,
}

public enum CustomRolloverRuleKind
{
    NthWeekdayOfMonth = 0,
    DaysBeforeExpiry = 1,
    FixedDayOfMonth = 2,
}

public sealed record TradingSessionRule
{
    public required DayOfWeek OpenDay { get; init; }

    public required TimeOnly OpenTime { get; init; }

    public required DayOfWeek CloseDay { get; init; }

    public required TimeOnly CloseTime { get; init; }

    public bool SessionEnd { get; init; }

    public string? Label { get; init; }
}

public sealed record NthWeekdayRolloverRule
{
    public required int Nth { get; init; }

    public required DayOfWeek Weekday { get; init; }

    /// <summary>Trading-day offset from the Nth weekday anchor (negative = before).</summary>
    public int TradingDayOffset { get; init; }
}

public sealed record DaysBeforeExpiryRolloverRule
{
    public required int TradingDaysBeforeExpiry { get; init; }

    public bool UseCalendarDays { get; init; }
}

public sealed record FixedDayOfMonthRolloverRule
{
    public required int DayOfMonth { get; init; }

    public int TradingDayOffset { get; init; }
}

public sealed record ContinuousFuturesConfig
{
    public required string RootSymbol { get; init; }

    public required IReadOnlyList<int> ContractMonths { get; init; }

    public string? ContractCodePrefix { get; init; }

    public required CustomRolloverRuleKind RolloverRuleType { get; init; }

    public NthWeekdayRolloverRule? NthWeekday { get; init; }

    public DaysBeforeExpiryRolloverRule? DaysBeforeExpiry { get; init; }

    public FixedDayOfMonthRolloverRule? FixedDayOfMonth { get; init; }

    public required TimeOnly RolloverTime { get; init; }

    public ContinuousBackAdjustmentMode BackAdjustmentMode { get; init; }

    /// <summary>1 = front month, 2 = second nearest, etc.</summary>
    public int ContractRankNearest { get; init; } = 1;

    public CustomFuturesRolloverMode RolloverMode { get; init; } = CustomFuturesRolloverMode.Legacy;

    /// <summary>Contract month letters when set; interpretation follows <see cref="MonthCodeScheme"/>.</summary>
    public IReadOnlyList<string> ContractMonthLetters { get; init; } = [];

    public FuturesMonthCodeScheme MonthCodeScheme { get; init; } = FuturesMonthCodeScheme.Auto;

    public int TradingDaysPriorToExpiration { get; init; }

    public int OffsetMonthsPrior { get; init; }

    public int DaysOfHigher { get; init; } = 1;

    public CustomFuturesEventMetric EventMetric { get; init; } = CustomFuturesEventMetric.Volume;
}

public sealed record SymbolDefinition
{
    public required string Symbol { get; init; }

    public string? DisplayName { get; init; }

    public string? Description { get; init; }

    public SymbolAssetClass AssetClass { get; init; } = SymbolAssetClass.Futures;

    public required string Exchange { get; init; }

    public required int PriceScaleDenominator { get; init; }

    public required int MinMovement { get; init; }

    public required decimal BigPointValue { get; init; }

    public required string Currency { get; init; }

    public string SessionTimeZone { get; init; } = "Asia/Taipei";

    public IReadOnlyList<TradingSessionRule> Sessions { get; init; } = [];

    public bool IsContinuous { get; init; }

    public ContinuousFuturesConfig? ContinuousConfig { get; init; }

    public bool IsBuiltIn { get; init; }

    /// <summary>QuoteManager storage partition: custom, fubon, or taifex.</summary>
    public string? StorageSourceId { get; init; }

    /// <summary>QuoteManager symbol root for dictionary inheritance and continuous stitching.</summary>
    public string? SymbolRoot { get; init; }

    /// <summary>Optional broker order / API code when chart symbol differs from execution.</summary>
    public string? ExecutionSymbol { get; init; }

    public decimal TickSize => PriceScaleDenominator <= 0
        ? MinMovement
        : MinMovement / (decimal)PriceScaleDenominator;
}

public sealed record ActiveContractResolution
{
    public required string ContinuousSymbol { get; init; }

    public required string RootSymbol { get; init; }

    public required string CanonicalContractId { get; init; }

    public string? BrokerMarketDataSymbol { get; init; }

    public required string ExpiryYyyyMm { get; init; }

    public DateOnly LastTradingDay { get; init; }

    public required DateOnly RolloverTradingDay { get; init; }

    public required TimeOnly RolloverTime { get; init; }

    public string? NextExpiryYyyyMm { get; init; }

    public required DateTimeOffset EffectiveFrom { get; init; }

    public string OutrightInstrumentId => $"{RootSymbol}-{ExpiryYyyyMm}";
}

public sealed record ContinuousContractSegment
{
    public required string ExpiryYyyyMm { get; init; }

    public required string CanonicalSymbol { get; init; }

    public string? BrokerSymbol { get; init; }

    public required UtcNanoseconds SegmentStartInclusive { get; init; }

    public required UtcNanoseconds SegmentEndExclusive { get; init; }

    /// <summary>Exchange trading day when this contract month rolls off (used for daily bar stitching).</summary>
    public required DateOnly RolloverTradingDay { get; init; }
}

public sealed record RolloverScheduleEntry
{
    public required DateOnly RolloverTradingDay { get; init; }

    public required TimeOnly RolloverTime { get; init; }

    public required string FromExpiryYyyyMm { get; init; }

    public required string ToExpiryYyyyMm { get; init; }

    public required string ToCanonicalContractId { get; init; }

    public string? ToBrokerMarketDataSymbol { get; init; }
}