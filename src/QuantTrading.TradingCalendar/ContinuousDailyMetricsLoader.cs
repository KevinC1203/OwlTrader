namespace QuantTrading.TradingCalendar;

/// <summary>Loads chronological daily volume/OI tails for event-based continuous rollover.</summary>
public delegate IReadOnlyList<DatedCustomFuturesDailyMetrics> ContinuousDailyMetricsLoader(
    string contractInstrumentId,
    string storageSourceId);

public readonly record struct DatedCustomFuturesDailyMetrics(
    DateOnly TradingDay,
    CustomFuturesDailyMetrics Metrics);