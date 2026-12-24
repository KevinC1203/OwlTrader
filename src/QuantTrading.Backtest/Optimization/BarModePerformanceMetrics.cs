namespace QuantTrading.Backtest.Optimization;

using QuantTrading.Backtest.BarMode;
using QuantTrading.Domain;

public sealed record BarModePerformanceMetrics(
    decimal NetProfit,
    decimal TotalFees,
    int TradeCount,
    double WinRate,
    double ProfitFactor,
    decimal MaxDrawdown,
    double SharpeRatio,
    double ReturnOverMaxDrawdown);

public static class BarModePerformanceAnalyzer
{
    public static BarModePerformanceMetrics Analyze(BarModeBacktestResult result, decimal initialCapital)
    {
        var netProfit = result.RealizedPnL - result.TotalFees;
        var tradePnls = ExtractRoundTripPnls(result.Fills);
        var tradeCount = tradePnls.Count;
        var wins = tradePnls.Count(static p => p > 0m);
        var winRate = tradeCount == 0 ? 0d : (double)wins / tradeCount;
        var grossProfit = tradePnls.Where(static p => p > 0m).Sum();
        var grossLoss = tradePnls.Where(static p => p < 0m).Sum();
        var profitFactor = grossLoss == 0m
            ? grossProfit > 0m ? double.PositiveInfinity : 0d
            : (double)(grossProfit / Math.Abs(grossLoss));

        var maxDrawdown = ComputeMaxDrawdown(result.Fills, initialCapital, result.TotalFees, result.RealizedPnL);
        var sharpe = ComputeSharpe(tradePnls);
        var romad = maxDrawdown > 0m ? (double)(netProfit / maxDrawdown) : netProfit > 0m ? double.PositiveInfinity : 0d;

        return new BarModePerformanceMetrics(
            netProfit,
            result.TotalFees,
            tradeCount,
            winRate,
            profitFactor,
            maxDrawdown,
            sharpe,
            romad);
    }

    public static double ObjectiveScore(BarModePerformanceMetrics metrics, OptimizationObjective objective) =>
        objective switch
        {
            OptimizationObjective.NetProfit => (double)metrics.NetProfit,
            OptimizationObjective.SharpeRatio => metrics.SharpeRatio,
            OptimizationObjective.ProfitFactor => metrics.ProfitFactor,
            OptimizationObjective.ReturnOverMaxDrawdown => metrics.ReturnOverMaxDrawdown,
            OptimizationObjective.WinRate => metrics.WinRate,
            _ => (double)metrics.NetProfit,
        };

    private static List<decimal> ExtractRoundTripPnls(IReadOnlyList<Fill> fills)
    {
        var trades = new List<decimal>();
        var position = 0;
        decimal entryNotional = 0m;
        var tradePnl = 0m;

        foreach (var fill in fills)
        {
            var qty = (int)fill.Quantity.Value;
            var price = fill.Price.Value;
            var sideSign = fill.Side == OrderSide.Buy ? 1 : -1;
            var commission = fill.Commission.Value;

            if (position == 0)
            {
                position = sideSign * qty;
                entryNotional = price * qty;
                tradePnl = -commission;
                continue;
            }

            if (Math.Sign(sideSign) == Math.Sign(position))
            {
                entryNotional += price * qty;
                position += sideSign * qty;
                tradePnl -= commission;
                continue;
            }

            var closing = Math.Min(qty, Math.Abs(position));
            var avgEntry = entryNotional / Math.Abs(position);
            var legPnl = position > 0
                ? (price - avgEntry) * closing
                : (avgEntry - price) * closing;
            tradePnl += legPnl - commission;
            var remaining = qty - closing;
            position += sideSign * closing;

            if (position == 0)
            {
                trades.Add(tradePnl);
                tradePnl = 0m;
                entryNotional = 0m;
                if (remaining > 0)
                {
                    position = sideSign * remaining;
                    entryNotional = price * remaining;
                    tradePnl = -commission;
                }
            }
            else
            {
                entryNotional = Math.Abs(position) * price;
            }
        }

        return trades;
    }

    private static decimal ComputeMaxDrawdown(
        IReadOnlyList<Fill> fills,
        decimal initialCapital,
        decimal totalFees,
        decimal realizedPnL)
    {
        if (fills.Count == 0)
        {
            return 0m;
        }

        decimal equity = initialCapital;
        decimal peak = equity;
        decimal maxDd = 0m;
        var position = 0;
        decimal avgEntry = 0m;
        decimal realized = 0m;
        decimal fees = 0m;

        foreach (var fill in fills)
        {
            var qty = (int)fill.Quantity.Value;
            var price = fill.Price.Value;
            var commission = fill.Commission.Value;
            fees += commission;

            if (fill.Side == OrderSide.Buy)
            {
                if (position < 0)
                {
                    var cover = Math.Min(qty, Math.Abs(position));
                    realized += (avgEntry - price) * cover;
                    position += cover;
                    qty -= cover;
                }

                if (qty > 0 && position >= 0)
                {
                    var newPos = position + qty;
                    avgEntry = position == 0 ? price : ((avgEntry * position) + (price * qty)) / newPos;
                    position = newPos;
                }
            }
            else
            {
                if (position > 0)
                {
                    var close = Math.Min(qty, position);
                    realized += (price - avgEntry) * close;
                    position -= close;
                    qty -= close;
                }

                if (qty > 0 && position <= 0)
                {
                    var newPos = position - qty;
                    avgEntry = position == 0 ? price : ((avgEntry * Math.Abs(position)) + (price * qty)) / Math.Abs(newPos);
                    position = newPos;
                }
            }

            equity = initialCapital + realized - fees;
            if (equity > peak)
            {
                peak = equity;
            }

            var dd = peak - equity;
            if (dd > maxDd)
            {
                maxDd = dd;
            }
        }

        _ = totalFees;
        _ = realizedPnL;
        return maxDd;
    }

    private static double ComputeSharpe(IReadOnlyList<decimal> tradePnls)
    {
        if (tradePnls.Count < 2)
        {
            return 0d;
        }

        var values = tradePnls.Select(static p => (double)p).ToArray();
        var mean = values.Average();
        var variance = values.Select(v => (v - mean) * (v - mean)).Average();
        var std = Math.Sqrt(variance);
        if (std < 1e-12)
        {
            return mean > 0 ? double.PositiveInfinity : 0d;
        }

        return mean / std * Math.Sqrt(values.Length);
    }
}