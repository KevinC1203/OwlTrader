namespace QuantTrading.Strategy;

public sealed record StrategyPositionSnapshot(
    int NetQuantity,
    decimal AvgEntryPrice,
    long? EntryTimestampNs,
    int EntryBarIndex,
    double StopLossPoints,
    double ProfitTargetPoints,
    double TrailingStopPoints,
    double PeakFavorablePrice,
    double TroughFavorablePrice,
    bool RestoredPositionPending);