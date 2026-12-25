namespace QuantTrading.Backtest.Reporting;

using System.Globalization;
using QuantTrading.Backtest.BarMode;
using QuantTrading.Domain;

public static class BacktestPerformanceReportCalculator
{
    private static readonly TimeZoneInfo TaipeiTz = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "Taipei Standard Time" : "Asia/Taipei");

    public sealed record ComputeContext(
        string StrategyDisplayName,
        string StrategyId,
        string InstrumentId,
        string BarType,
        string Session,
        string? StartDateTaipei,
        string? EndDateTaipei,
        decimal InitialCapitalTwd,
        decimal PointValueTwd,
        decimal CommissionPerUnit,
        decimal SlippagePerUnit,
        DateTimeOffset GeneratedAtUtc);

    /// <summary>
    /// Closed round-trip summary aligned with the backtest performance report (excludes open-position entry fees from net P&amp;L).
    /// </summary>
    public static BacktestPerformanceSummaryBucket SummarizeRoundTripTrades(
        IReadOnlyList<BacktestRoundTripTradeRow> trades,
        decimal initialCapitalTwd)
    {
        var ordered = trades.OrderBy(static t => t.ExitTimeUtc, StringComparer.Ordinal).ToList();
        decimal cumulative = 0m;
        for (var i = 0; i < ordered.Count; i++)
        {
            cumulative += ordered[i].NetProfitTwd;
            ordered[i].TradeNumber = i + 1;
            ordered[i].CumulativeNetProfitTwd = cumulative;
        }

        var equity = BuildEquityCurve(ordered, initialCapitalTwd);
        return SummarizeBucket(ordered, equity, initialCapitalTwd);
    }

    public static BacktestPerformanceSummaryBucket ComputeAllClosedTradeSummary(
        BarModeBacktestResult result,
        IReadOnlyList<Bar> data1,
        decimal initialCapitalTwd,
        decimal pointValueTwd,
        decimal slippagePerUnit)
    {
        var trades = BuildRoundTripTrades(result.Fills, pointValueTwd, slippagePerUnit, data1);
        var equity = BuildEquityCurve(trades, initialCapitalTwd);
        return SummarizeBucket(trades, equity, initialCapitalTwd);
    }

    public static BacktestPerformanceReport Compute(
        BarModeBacktestResult result,
        IReadOnlyList<Bar> data1,
        ComputeContext context)
    {
        var trades = BuildRoundTripTrades(
            result.Fills,
            context.PointValueTwd,
            context.SlippagePerUnit,
            data1);

        var equity = BuildEquityCurve(trades, context.InitialCapitalTwd);
        var allBucket = SummarizeBucket(trades, equity, context.InitialCapitalTwd);
        var longTrades = trades.Where(static t => string.Equals(t.Direction, "Long", StringComparison.Ordinal)).ToList();
        var shortTrades = trades.Where(static t => string.Equals(t.Direction, "Short", StringComparison.Ordinal)).ToList();
        var longEquity = BuildEquityCurve(longTrades, context.InitialCapitalTwd);
        var shortEquity = BuildEquityCurve(shortTrades, context.InitialCapitalTwd);

        return new BacktestPerformanceReport
        {
            Header = new BacktestReportHeader
            {
                StrategyDisplayName = context.StrategyDisplayName,
                StrategyId = context.StrategyId,
                InstrumentId = context.InstrumentId,
                BarType = context.BarType,
                Session = context.Session,
                StartDateTaipei = context.StartDateTaipei,
                EndDateTaipei = context.EndDateTaipei,
                PointValueTwd = context.PointValueTwd,
                CommissionPerUnit = context.CommissionPerUnit,
                SlippagePerUnit = context.SlippagePerUnit,
                InitialCapitalTwd = context.InitialCapitalTwd,
                GeneratedAtUtc = context.GeneratedAtUtc.ToString("O", CultureInfo.InvariantCulture),
            },
            All = allBucket,
            Long = SummarizeBucket(longTrades, longEquity, context.InitialCapitalTwd),
            Short = SummarizeBucket(shortTrades, shortEquity, context.InitialCapitalTwd),
            TradeList = trades,
            EquityCurve = equity,
            MonthlyReturns = BuildPeriodReturns(trades, equity, context.InitialCapitalTwd, annual: false),
            AnnualReturns = BuildPeriodReturns(trades, equity, context.InitialCapitalTwd, annual: true),
        };
    }

    internal static List<BacktestRoundTripTradeRow> BuildRoundTripTrades(
        IReadOnlyList<Fill> fills,
        decimal pointValueTwd,
        decimal slippagePerUnit,
        IReadOnlyList<Bar> data1)
    {
        var completed = new List<BacktestRoundTripTradeRow>();
        var position = 0;
        decimal entryNotional = 0m;
        decimal tradePnlTwd = 0m;
        var tradeCommission = 0m;
        var tradeSlippage = 0m;
        var entryTime = default(UtcNanoseconds);
        var entrySignal = string.Empty;
        var tradeDirection = string.Empty;
        var tradeQty = 0;
        var exitTime = default(UtcNanoseconds);
        var exitSignal = string.Empty;
        decimal exitNotional = 0m;
        var exitQty = 0;

        void CompleteTrade()
        {
            if (tradeQty <= 0)
            {
                return;
            }

            var avgEntry = entryNotional / tradeQty;
            var avgExit = exitQty > 0 ? exitNotional / exitQty : avgEntry;
            var pointsPnl = tradeDirection == "Long"
                ? (avgExit - avgEntry) * tradeQty
                : (avgEntry - avgExit) * tradeQty;

            completed.Add(new BacktestRoundTripTradeRow
            {
                TradeNumber = completed.Count + 1,
                Direction = tradeDirection,
                EntryTimeUtc = FormatUtc(entryTime),
                EntryPrice = avgEntry,
                ExitTimeUtc = FormatUtc(exitTime),
                ExitPrice = avgExit,
                Quantity = tradeQty,
                PointsPnL = pointsPnl,
                CommissionTwd = tradeCommission,
                SlippageTwd = tradeSlippage,
                NetProfitTwd = tradePnlTwd,
                BarsHeld = CountBarsHeld(entryTime, exitTime, data1),
                EntrySignal = entrySignal,
                ExitSignal = exitSignal,
            });

            tradePnlTwd = 0m;
            tradeCommission = 0m;
            tradeSlippage = 0m;
            tradeQty = 0;
            entryNotional = 0m;
            exitNotional = 0m;
            exitQty = 0;
            entrySignal = string.Empty;
            exitSignal = string.Empty;
            tradeDirection = string.Empty;
        }

        void BeginTrade(int signedQty, decimal price, Fill fill, string leg)
        {
            position = signedQty;
            tradeQty = Math.Abs(signedQty);
            entryNotional = price * tradeQty;
            entryTime = fill.EventTimestamp;
            entrySignal = leg;
            tradeDirection = signedQty > 0 ? "Long" : "Short";
            tradeCommission = fill.Commission.Value;
            tradeSlippage = slippagePerUnit * tradeQty;
            exitTime = default;
            exitNotional = 0m;
            exitQty = 0;
            tradePnlTwd = -tradeCommission;
        }

        foreach (var fill in fills)
        {
            var qty = (int)fill.Quantity.Value;
            var price = fill.Price.Value;
            var sideSign = fill.Side == OrderSide.Buy ? 1 : -1;
            var commission = fill.Commission.Value;
            var slippage = slippagePerUnit * qty;
            var leg = ParseLegTag(fill.FillId.Value);

            if (position == 0)
            {
                BeginTrade(sideSign * qty, price, fill, leg);
                continue;
            }

            if (Math.Sign(sideSign) == Math.Sign(position))
            {
                entryNotional += price * qty;
                position += sideSign * qty;
                tradeQty = Math.Abs(position);
                tradeCommission += commission;
                tradeSlippage += slippage;
                tradePnlTwd -= commission;
                continue;
            }

            var closing = Math.Min(qty, Math.Abs(position));
            var avgEntry = entryNotional / Math.Abs(position);
            var legPnl = (position > 0
                ? (price - avgEntry) * closing
                : (avgEntry - price) * closing) * pointValueTwd;
            tradePnlTwd += legPnl - commission;
            tradeCommission += commission;
            tradeSlippage += slippage;
            exitTime = fill.EventTimestamp;
            exitSignal = leg;
            exitNotional += price * closing;
            exitQty += closing;
            var remaining = qty - closing;
            position += sideSign * closing;

            if (position == 0)
            {
                CompleteTrade();
                if (remaining > 0)
                {
                    BeginTrade(sideSign * remaining, price, fill, leg);
                }
            }
            else
            {
                entryNotional = Math.Abs(position) * price;
                tradeQty = Math.Abs(position);
            }
        }

        for (var i = 0; i < completed.Count; i++)
        {
            completed[i].CumulativeNetProfitTwd = completed.Take(i + 1).Sum(static t => t.NetProfitTwd);
        }

        return completed;
    }

    private static BacktestPerformanceSummaryBucket SummarizeBucket(
        IReadOnlyList<BacktestRoundTripTradeRow> trades,
        IReadOnlyList<BacktestEquityCurvePoint> equity,
        decimal initialCapital)
    {
        var pnls = trades.Select(static t => t.NetProfitTwd).ToList();
        var wins = pnls.Where(static p => p > 0m).ToList();
        var losses = pnls.Where(static p => p < 0m).ToList();
        var evens = pnls.Count(static p => p == 0m);
        var grossProfit = wins.Sum();
        var grossLoss = losses.Sum();
        var totalNet = pnls.Sum();
        var tradeCount = trades.Count;

        var profitFactor = grossLoss == 0m
            ? grossProfit > 0m ? double.PositiveInfinity : 0d
            : (double)(grossProfit / Math.Abs(grossLoss));

        var maxDd = equity.Count == 0 ? 0m : equity.Max(static p => -p.DrawdownTwd);
        var peak = equity.Count == 0 ? initialCapital : equity.Max(static p => p.PeakEquityTwd);
        var maxDdPct = peak > 0m ? (double)(maxDd / peak) * 100d : 0d;
        var romad = maxDd > 0m ? (double)(totalNet / maxDd) : totalNet > 0m ? double.PositiveInfinity : 0d;

        return new BacktestPerformanceSummaryBucket
        {
            TotalNetProfitTwd = totalNet,
            GrossProfitTwd = grossProfit,
            GrossLossTwd = grossLoss,
            ProfitFactor = profitFactor,
            TotalTrades = tradeCount,
            WinningTrades = wins.Count,
            LosingTrades = losses.Count,
            EvenTrades = evens,
            WinRatePercent = tradeCount == 0 ? 0d : (double)wins.Count / tradeCount * 100d,
            AvgTradeNetProfitTwd = tradeCount == 0 ? 0m : totalNet / tradeCount,
            AvgWinningTradeTwd = wins.Count == 0 ? 0m : grossProfit / wins.Count,
            AvgLosingTradeTwd = losses.Count == 0 ? 0m : grossLoss / losses.Count,
            PayoffRatio = ComputePayoff(wins, losses),
            LargestWinningTradeTwd = wins.Count == 0 ? 0m : wins.Max(),
            LargestLosingTradeTwd = losses.Count == 0 ? 0m : losses.Min(),
            MaxConsecutiveWinners = MaxConsecutive(pnls, positive: true),
            MaxConsecutiveLosers = MaxConsecutive(pnls, positive: false),
            MaxDrawdownTwd = maxDd,
            MaxDrawdownPercent = maxDdPct,
            ReturnOnMaxDrawdown = romad,
            SharpeRatio = ComputeSharpe(pnls),
            SortinoRatio = ComputeSortino(pnls),
            TotalCommissionTwd = trades.Sum(static t => t.CommissionTwd),
            TotalSlippageTwd = trades.Sum(static t => t.SlippageTwd),
            AvgBarsInTrade = trades.Count == 0 ? 0d : trades.Average(static t => t.BarsHeld),
        };
    }

    private static double ComputePayoff(IReadOnlyList<decimal> wins, IReadOnlyList<decimal> losses)
    {
        if (wins.Count == 0 || losses.Count == 0)
        {
            return 0d;
        }

        var avgWin = wins.Average();
        var avgLoss = losses.Average();
        if (avgLoss == 0m)
        {
            return double.PositiveInfinity;
        }

        return (double)(avgWin / Math.Abs(avgLoss));
    }

    private static int MaxConsecutive(IReadOnlyList<decimal> pnls, bool positive)
    {
        var best = 0;
        var current = 0;
        foreach (var p in pnls)
        {
            var match = positive ? p > 0m : p < 0m;
            if (match)
            {
                current++;
                best = Math.Max(best, current);
            }
            else
            {
                current = 0;
            }
        }

        return best;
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

    private static double ComputeSortino(IReadOnlyList<decimal> tradePnls)
    {
        if (tradePnls.Count < 2)
        {
            return 0d;
        }

        var values = tradePnls.Select(static p => (double)p).ToArray();
        var mean = values.Average();
        var downside = values.Where(v => v < 0).Select(v => v * v).ToArray();
        if (downside.Length == 0)
        {
            return mean > 0 ? double.PositiveInfinity : 0d;
        }

        var downsideDev = Math.Sqrt(downside.Average());
        if (downsideDev < 1e-12)
        {
            return mean > 0 ? double.PositiveInfinity : 0d;
        }

        return mean / downsideDev * Math.Sqrt(values.Length);
    }

    private static List<BacktestEquityCurvePoint> BuildEquityCurve(
        IReadOnlyList<BacktestRoundTripTradeRow> trades,
        decimal initialCapital)
    {
        var curve = new List<BacktestEquityCurvePoint>();
        decimal cumulative = 0m;
        decimal peak = initialCapital;
        foreach (var trade in trades)
        {
            cumulative += trade.NetProfitTwd;
            var equity = initialCapital + cumulative;
            if (equity > peak)
            {
                peak = equity;
            }

            var dd = peak - equity;
            curve.Add(new BacktestEquityCurvePoint
            {
                TimeUtc = trade.ExitTimeUtc,
                EquityTwd = equity,
                PeakEquityTwd = peak,
                DrawdownTwd = dd > 0m ? -dd : 0m,
                DrawdownPercent = peak > 0m ? (double)(dd / peak) * 100d : 0d,
            });
        }

        return curve;
    }

    private static List<BacktestPeriodReturnRow> BuildPeriodReturns(
        IReadOnlyList<BacktestRoundTripTradeRow> trades,
        IReadOnlyList<BacktestEquityCurvePoint> equity,
        decimal initialCapital,
        bool annual)
    {
        var grouped = trades
            .GroupBy(t => GetPeriodKey(t.ExitTimeUtc, annual))
            .OrderBy(static g => g.Key, StringComparer.Ordinal)
            .ToList();

        var rows = new List<BacktestPeriodReturnRow>();
        decimal running = 0m;
        foreach (var group in grouped)
        {
            var periodTrades = group.ToList();
            var net = periodTrades.Sum(static t => t.NetProfitTwd);
            var wins = periodTrades.Count(static t => t.NetProfitTwd > 0m);
            running += net;
            var maxDd = PeriodMaxDrawdown(group.Key, equity, initialCapital, annual);
            rows.Add(new BacktestPeriodReturnRow
            {
                Period = group.Key,
                NetProfitTwd = net,
                Trades = periodTrades.Count,
                WinningTrades = wins,
                WinRatePercent = periodTrades.Count == 0 ? 0d : (double)wins / periodTrades.Count * 100d,
                MaxDrawdownTwd = maxDd,
                CumulativeNetProfitTwd = running,
            });
        }

        return rows;
    }

    private static decimal PeriodMaxDrawdown(
        string period,
        IReadOnlyList<BacktestEquityCurvePoint> equity,
        decimal initialCapital,
        bool annual)
    {
        var points = equity
            .Where(p => string.Equals(GetPeriodKey(p.TimeUtc, annual), period, StringComparison.Ordinal))
            .ToList();
        if (points.Count == 0)
        {
            return 0m;
        }

        decimal peak = initialCapital;
        decimal maxDd = 0m;
        foreach (var p in points)
        {
            peak = Math.Max(peak, p.PeakEquityTwd);
            var dd = peak - p.EquityTwd;
            if (dd > maxDd)
            {
                maxDd = dd;
            }
        }

        return maxDd;
    }

    private static string GetPeriodKey(string timeUtc, bool annual)
    {
        if (!DateTimeOffset.TryParse(timeUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
        {
            return annual ? "unknown" : "unknown";
        }

        var local = TimeZoneInfo.ConvertTime(dto, TaipeiTz);
        return annual
            ? local.Year.ToString(CultureInfo.InvariantCulture)
            : $"{local.Year:0000}-{local.Month:00}";
    }

    private static int CountBarsHeld(UtcNanoseconds entry, UtcNanoseconds exit, IReadOnlyList<Bar> data1)
    {
        if (data1.Count == 0)
        {
            return 0;
        }

        var count = 0;
        foreach (var bar in data1)
        {
            if (bar.EndTimestamp.Value > entry.Value && bar.EndTimestamp.Value <= exit.Value)
            {
                count++;
            }
        }

        return Math.Max(1, count);
    }

    private static string FormatUtc(UtcNanoseconds ns) =>
        DateTimeOffset.FromUnixTimeMilliseconds(ns.Value / 1_000_000L).ToString("O", CultureInfo.InvariantCulture);

    internal static string ParseLegTag(string fillId)
    {
        if (string.IsNullOrEmpty(fillId))
        {
            return string.Empty;
        }

        var parts = fillId.Split('-', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 4 ? string.Join('-', parts.Skip(3)) : fillId;
    }
}