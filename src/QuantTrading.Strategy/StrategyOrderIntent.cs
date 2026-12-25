namespace QuantTrading.Strategy;

using QuantTrading.Domain;

public enum StrategyOrderActionKind
{
    Buy,
    SellShort,
    ExitLong,
    ExitShort,
}

public enum StrategyOrderExecutionStyle
{
    /// <summary>Fill at bar close (bar-mode backtest default).</summary>
    MarketAtBarClose,

    /// <summary>Stop order; fill when bar range touches trigger (intrabar).</summary>
    Stop,

    /// <summary>Limit order; fill when bar range touches trigger (intrabar).</summary>
    Limit,
}

public sealed record StrategyOrderIntent(
    StrategyOrderActionKind Kind,
    int Quantity,
    string? Label,
    UtcNanoseconds BarCloseTime,
    StrategyOrderExecutionStyle ExecutionStyle = StrategyOrderExecutionStyle.MarketAtBarClose,
    decimal? TriggerPrice = null,
    bool ActivatesNextBar = false);