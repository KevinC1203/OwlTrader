namespace QuantTrading.Backtest.BarMode;

using QuantTrading.Domain;
using QuantTrading.Strategy;

/// <summary>
/// Bar-mode intrabar fill simulation for stop/limit orders using OHLC touch rules.
/// </summary>
public static class BarModeIntrabarFillMatcher
{
    public static bool TryFill(
        StrategyOrderIntent intent,
        Bar bar,
        decimal slippagePricePoints,
        out decimal fillPrice)
    {
        fillPrice = 0m;
        if (intent.ExecutionStyle is StrategyOrderExecutionStyle.MarketAtBarClose)
        {
            return false;
        }

        if (intent.TriggerPrice is not { } trigger)
        {
            return false;
        }

        var open = bar.Open.Value;
        var high = bar.High.Value;
        var low = bar.Low.Value;

        return intent.Kind switch
        {
            StrategyOrderActionKind.Buy => TryFillBuy(
                intent.ExecutionStyle,
                trigger,
                open,
                high,
                low,
                slippagePricePoints,
                out fillPrice),
            StrategyOrderActionKind.ExitShort => TryFillBuy(
                intent.ExecutionStyle,
                trigger,
                open,
                high,
                low,
                slippagePricePoints,
                out fillPrice),
            StrategyOrderActionKind.SellShort => TryFillSell(
                intent.ExecutionStyle,
                trigger,
                open,
                high,
                low,
                slippagePricePoints,
                out fillPrice),
            StrategyOrderActionKind.ExitLong => TryFillSell(
                intent.ExecutionStyle,
                trigger,
                open,
                high,
                low,
                slippagePricePoints,
                out fillPrice),
            _ => false,
        };
    }

    /// <summary>Long entry / cover short: buy side.</summary>
    private static bool TryFillBuy(
        StrategyOrderExecutionStyle style,
        decimal trigger,
        decimal open,
        decimal high,
        decimal low,
        decimal slip,
        out decimal fillPrice)
    {
        fillPrice = 0m;
        if (style == StrategyOrderExecutionStyle.Stop)
        {
            if (high < trigger)
            {
                return false;
            }

            var raw = open > trigger ? open : trigger;
            fillPrice = raw + slip;
            return true;
        }

        if (low > trigger)
        {
            return false;
        }

        var limitRaw = open < trigger ? open : trigger;
        fillPrice = limitRaw + slip;
        return true;
    }

    /// <summary>Short entry / exit long: sell side.</summary>
    private static bool TryFillSell(
        StrategyOrderExecutionStyle style,
        decimal trigger,
        decimal open,
        decimal high,
        decimal low,
        decimal slip,
        out decimal fillPrice)
    {
        fillPrice = 0m;
        if (style == StrategyOrderExecutionStyle.Stop)
        {
            if (low > trigger)
            {
                return false;
            }

            var raw = open < trigger ? open : trigger;
            fillPrice = raw - slip;
            return true;
        }

        if (high < trigger)
        {
            return false;
        }

        var limitRaw = open > trigger ? open : trigger;
        fillPrice = limitRaw - slip;
        return true;
    }
}