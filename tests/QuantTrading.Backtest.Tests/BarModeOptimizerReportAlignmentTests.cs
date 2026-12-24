namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest.BarMode;
using QuantTrading.Backtest.Optimization;
using QuantTrading.Backtest.Reporting;
using QuantTrading.DataEngine;
using QuantTrading.Domain;

public sealed class BarModeOptimizerReportAlignmentTests
{
    [Fact]
    public void REQ_Optimizer_AC01_ClosedTradeNetProfitAndDrawdown_MatchPerformanceReportWithOpenPosition()
    {
        const decimal initialCapital = 1_000_000m;
        const decimal pointValue = 200m;
        const decimal commission = 40m;
        const decimal slippage = 25m;
        var bars = Enumerable.Range(1, 5).Select(i => MakeBar(i, 10_000m + i)).ToList();
        var fills = new List<Fill>
        {
            MakeFill("open-long", OrderSide.Buy, 10_000m, 1, commission, bars[0].EndTimestamp),
            MakeFill("exit-long", OrderSide.Sell, 10_030m, 1, commission, bars[1].EndTimestamp),
            MakeFill("open-long", OrderSide.Buy, 10_040m, 1, commission, bars[4].EndTimestamp),
        };

        var result = new BarModeBacktestResult
        {
            Fills = fills,
            RealizedPnL = 30m * pointValue,
            TotalFees = fills.Sum(static f => f.Commission.Value),
            Warnings = ["Backtest ended with open position 1."],
        };

        var report = BacktestPerformanceReportCalculator.Compute(
            result,
            bars,
            new BacktestPerformanceReportCalculator.ComputeContext(
                "Test",
                "tx-trend-atr",
                "TX",
                "15m",
                "regular",
                "2025-12-03",
                "2026-12-02",
                initialCapital,
                pointValue,
                commission,
                slippage,
                DateTimeOffset.UtcNow));

        var optimizer = BarModePerformanceAnalyzer.Analyze(
            result,
            initialCapital,
            pointValue,
            bars,
            slippage);

        Assert.Equal(report.All.TotalNetProfitTwd, optimizer.NetProfit);
        Assert.Equal(report.All.MaxDrawdownTwd, optimizer.MaxDrawdown);
        Assert.Equal(1, optimizer.TradeCount);
        Assert.NotEqual(result.RealizedPnL - result.TotalFees, optimizer.NetProfit);
    }

    private static Fill MakeFill(
        string leg,
        OrderSide side,
        decimal price,
        int qty,
        decimal commission,
        UtcNanoseconds ts) =>
        new()
        {
            FillId = new FillId($"bar-0-{side}-{leg}"),
            OrderId = new OrderId($"bar-order-0-{leg}"),
            InstrumentId = new InstrumentId("TX"),
            Price = new Price(price),
            Quantity = new Quantity(qty),
            Side = side,
            Commission = new Money(commission),
            Currency = "TWD",
            EventTimestamp = ts,
            ReceiveTimestamp = ts,
        };

    private static Bar MakeBar(int i, decimal close)
    {
        var ns = i * 60_000_000_000L;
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
}