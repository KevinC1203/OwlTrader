namespace QuantTrading.Strategy;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed record ScannerColumnDefinition(string Key, string Label, string Align = "right");

public enum ScannerSignalState
{
    Idle = 0,
    Watching = 1,
    Triggered = 2,
    Working = 3,
    InPosition = 4,
    Faulted = 5,
}

public sealed record ScannerSymbolPosition(
    int NetQuantity,
    decimal AvgEntryPrice,
    decimal RealizedPnL,
    decimal UnrealizedPnL)
{
    public static ScannerSymbolPosition Flat { get; } = new(0, 0m, 0m, 0m);
}

public interface IScannerStrategyContext
{
    IReadOnlyList<InstrumentId> Universe { get; }

    IClock Clock { get; }

    QuoteTick? GetLatestQuote(InstrumentId symbol);

    TradeTick? GetLatestTrade(InstrumentId symbol);

    ScannerSymbolPosition GetPosition(InstrumentId symbol);

    IReadOnlyList<Order> GetWorkingOrders(InstrumentId symbol);

    string SubmitSpreadLimitOrder(
        InstrumentId spreadId,
        OrderSide side,
        decimal price,
        int quantity,
        TimeInForce tif = TimeInForce.ImmediateOrCancel,
        string? tag = null);

    string SubmitSingleLimitOrder(
        InstrumentId symbol,
        OrderSide side,
        decimal price,
        int quantity,
        TimeInForce tif = TimeInForce.Day,
        string? tag = null);

    void CancelOrder(string clientOrderId);

    void SetRowState(
        InstrumentId symbol,
        ScannerSignalState state,
        string? reason,
        IReadOnlyDictionary<string, string>? customColumns = null);

    void Log(StrategyLogLevel level, string message);
}
