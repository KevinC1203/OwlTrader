namespace QuantTrading.Strategy;

using QuantTrading.Domain;

public enum StrategyOrderActionKind
{
    Buy,
    SellShort,
    ExitLong,
    ExitShort,
}

public sealed record StrategyOrderIntent(
    StrategyOrderActionKind Kind,
    int Quantity,
    string? Label,
    UtcNanoseconds BarCloseTime);