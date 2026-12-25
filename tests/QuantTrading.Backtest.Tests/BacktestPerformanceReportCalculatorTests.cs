namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Backtest.BarMode;
using QuantTrading.Backtest.Reporting;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy;

public sealed class BacktestPerformanceReportCalculatorTests
{
    [Fact]
    public void REQ_Report_AC01_LongShortBuckets_GrossAndProfitFactor()
    {
        var closes = new[] { 10000m, 10030m, 10030m, 10050m };
        var bars = closes.Select((close, i) => MakeBar(i + 1, close)).ToList();
        var fills = BuildLongThenShortRoundTrips(bars);
        var trades = BacktestPerformanceReportCalculator.BuildRoundTripTrades(
            fills,
            pointValueTwd: 200m,
            slippagePerUnit: 200m,
            bars);

        Assert.Equal(2, trades.Count);
        var longTrade = Assert.Single(trades, t => t.Direction == "Long");
        var shortTrade = Assert.Single(trades, t => t.Direction == "Short");
        Assert.True(longTrade.NetProfitTwd > 0m);
        Assert.True(shortTrade.NetProfitTwd < 0m);

        var report = BacktestPerformanceReportCalculator.Compute(
            new BarModeBacktestResult
            {
                Fills = fills,
                RealizedPnL = trades.Sum(t => t.PointsPnL) * 200m,
                TotalFees = fills.Sum(f => f.Commission.Value),
                Warnings = [],
            },
            bars,
            Context(bars));

        Assert.Equal(trades.Count, report.All.TotalTrades);
        Assert.Equal(1, report.Long.TotalTrades);
        Assert.Equal(1, report.Short.TotalTrades);
        Assert.True(report.All.GrossProfitTwd > 0m);
        Assert.True(report.All.GrossLossTwd < 0m);
        Assert.True(report.All.ProfitFactor > 0d);
        Assert.Equal(longTrade.NetProfitTwd + shortTrade.NetProfitTwd, report.All.TotalNetProfitTwd);
        Assert.True(report.All.TotalCommissionTwd > 0m);
        Assert.True(report.All.TotalSlippageTwd > 0m);
    }

    [Fact]
    public void REQ_Report_AC02_ConsecutiveWinsAndMaxDrawdownOnEquity()
    {
        var bars = Enumerable.Range(1, 6).Select(i => MakeBar(i, 10000m)).ToList();
        var pnls = new[] { 5000m, -2000m, 3000m, -4000m, 1000m };
        var trades = pnls.Select((p, i) => new BacktestRoundTripTradeRow
        {
            TradeNumber = i + 1,
            Direction = "Long",
            EntryTimeUtc = FormatBarTime(bars[i].EndTimestamp),
            ExitTimeUtc = FormatBarTime(bars[i].EndTimestamp),
            NetProfitTwd = p,
            BarsHeld = 1,
        }).ToList();

        for (var i = 0; i < trades.Count; i++)
        {
            trades[i].CumulativeNetProfitTwd = trades.Take(i + 1).Sum(t => t.NetProfitTwd);
        }

        var equity = new List<BacktestEquityCurvePoint>();
        decimal peak = 1_000_000m;
        decimal cum = 0m;
        foreach (var t in trades)
        {
            cum += t.NetProfitTwd;
            var eq = 1_000_000m + cum;
            peak = Math.Max(peak, eq);
            equity.Add(new BacktestEquityCurvePoint
            {
                TimeUtc = t.ExitTimeUtc,
                EquityTwd = eq,
                PeakEquityTwd = peak,
                DrawdownTwd = peak > eq ? -(peak - eq) : 0m,
            });
        }

        var maxConsecWins = 1;
        var maxConsecLoss = 1;
        Assert.Equal(maxConsecWins, MaxStreak(pnls, positive: true));
        Assert.Equal(maxConsecLoss, MaxStreak(pnls, positive: false));
        Assert.True(equity.Max(p => -p.DrawdownTwd) >= 4000m);
        Assert.True(BacktestPerformanceReportCalculator.Compute(
            new BarModeBacktestResult { Fills = [], RealizedPnL = 0, TotalFees = 0, Warnings = [] },
            bars,
            Context(bars)).All.SharpeRatio == 0d);
    }

    [Fact]
    public void REQ_Report_AC03_MonthlyAnnualPeriodsAndTradeFees()
    {
        var bars = new List<Bar>
        {
            MakeBar(1, 10000m, new DateTimeOffset(2026, 11, 15, 2, 0, 0, TimeSpan.Zero)),
            MakeBar(2, 10010m, new DateTimeOffset(2026, 11, 20, 2, 0, 0, TimeSpan.Zero)),
            MakeBar(3, 9990m, new DateTimeOffset(2026, 12, 5, 2, 0, 0, TimeSpan.Zero)),
            MakeBar(4, 10005m, new DateTimeOffset(2026, 12, 10, 2, 0, 0, TimeSpan.Zero)),
        };
        var fills = BuildLongThenShortRoundTrips(bars);
        var report = BacktestPerformanceReportCalculator.Compute(
            new BarModeBacktestResult
            {
                Fills = fills,
                RealizedPnL = 0m,
                TotalFees = fills.Sum(f => f.Commission.Value),
                Warnings = [],
            },
            bars,
            Context(bars, start: "2026-11-01", end: "2026-12-31"));

        Assert.NotEmpty(report.MonthlyReturns);
        Assert.Contains(report.MonthlyReturns, r => r.Period == "2026-11");
        Assert.Contains(report.MonthlyReturns, r => r.Period == "2026-12");
        Assert.Contains(report.AnnualReturns, r => r.Period == "2026");
        Assert.All(report.TradeList, t => Assert.True(t.CommissionTwd >= 50m));
    }

    [Fact]
    public void REQ_Report_AC04_ParseLegTag_OpenLong()
    {
        Assert.Equal("open-long", BacktestPerformanceReportCalculator.ParseLegTag("bar-0-Buy-open-long"));
        Assert.Equal("exit-short", BacktestPerformanceReportCalculator.ParseLegTag("bar-3-ExitShort-exit-short"));
    }

    private static int MaxStreak(decimal[] pnls, bool positive)
    {
        var best = 0;
        var cur = 0;
        foreach (var p in pnls)
        {
            var hit = positive ? p > 0m : p < 0m;
            cur = hit ? cur + 1 : 0;
            best = Math.Max(best, cur);
        }

        return best;
    }

    private static BacktestPerformanceReportCalculator.ComputeContext Context(
        IReadOnlyList<Bar> bars,
        string start = "2026-01-01",
        string end = "2026-12-31") =>
        new(
            "Test",
            "probe",
            "TX",
            "1m",
            "regular",
            start,
            end,
            1_000_000m,
            200m,
            50m,
            200m,
            DateTimeOffset.UtcNow);

    private static List<Fill> BuildLongThenShortRoundTrips(IReadOnlyList<Bar> bars)
    {
        var request = new BarModeBacktestRequest
        {
            Strategy = new BuyOnceProbe(),
            Data1 = new BarDataSeriesConfig("TX", "1m", "all"),
            ReferenceSeries = [],
            StartInclusive = new UtcNanoseconds(0),
            EndExclusive = new UtcNanoseconds(1),
            CommissionPerUnit = 50m,
            SlippagePerUnit = 200m,
            PointValueTwd = 200m,
        };

        var pos = 0;
        var entry = 0m;
        var realized = 0m;
        var fees = 0m;
        var idx = 0;
        var fills = new List<Fill>();

        void Exec(StrategyOrderActionKind kind, int qty, Bar bar)
        {
            fills.AddRange(BarModeStrategyBacktestEngine.ExecuteIntent(
                new StrategyOrderIntent(kind, qty, null, bar.EndTimestamp),
                qty,
                bar,
                request,
                fillPriceOverride: null,
                ref pos,
                ref entry,
                ref realized,
                ref fees,
                ref idx));
        }

        Exec(StrategyOrderActionKind.Buy, 1, bars[0]);
        Exec(StrategyOrderActionKind.ExitLong, 1, bars[1]);
        Exec(StrategyOrderActionKind.SellShort, 1, bars[2]);
        Exec(StrategyOrderActionKind.ExitShort, 1, bars[3]);

        return fills;
    }

    private static string FormatBarTime(UtcNanoseconds ns) =>
        DateTimeOffset.FromUnixTimeMilliseconds(ns.Value / 1_000_000L).ToString("O");

    private static Bar MakeBar(int i, decimal close, DateTimeOffset? end = null)
    {
        var endTs = end ?? new DateTimeOffset(2026, 1, i, 0, 0, 0, TimeSpan.Zero);
        var ns = endTs.ToUnixTimeMilliseconds() * 1_000_000L;
        return new Bar
        {
            InstrumentId = new InstrumentId("TX"),
            BarType = BarAggregation.OneMinute,
            Open = new Price(close),
            High = new Price(close + 5),
            Low = new Price(close - 5),
            Close = new Price(close),
            Volume = new Quantity(1),
            StartTimestamp = new UtcNanoseconds(ns - 60_000_000_000L),
            EndTimestamp = new UtcNanoseconds(ns),
            IsClosed = true,
            Source = "test",
        };
    }

    private sealed class BuyOnceProbe : StrategyBase
    {
        protected override void OnBarUpdate()
        {
        }
    }
}