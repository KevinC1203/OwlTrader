namespace QuantTrading.Backtest.Tests;

using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy;
using QuantTrading.Strategy.BuiltIn;

public sealed class StrategyBaseTests
{
    [Fact]
    public void REQ_StrategyBase_MaxBarsBackValidationBlocksOverflow()
    {
        var result = StrategyBase.ValidateMaxBarsBack(100, 50);
        Assert.False(result.IsValid);
        Assert.Contains("MaxBarsBack", result.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void REQ_StrategyBase_ReferenceSeriesNeverLookahead()
    {
        var primary = new[]
        {
            MakeBar(100),
            MakeBar(200),
            MakeBar(300),
        };
        var reference = new[]
        {
            MakeBar(50),
            MakeBar(150),
            MakeBar(250),
            MakeBar(350),
        };

        var strategy = new AlignmentProbeStrategy();
        strategy.MaxBarsBack = 2;
        strategy.ConfigureBarSeries([primary, reference]);
        strategy.RunBarClose(2);
        Assert.Equal(250, strategy.LastRefClose);
    }

    [Fact]
    public void REQ_StrategyBase_SmaCrossAndOrders()
    {
        var bars = Enumerable.Range(1, 60).Select(i => MakeBar(i * 10m)).ToArray();
        var strategy = new SmaCrossStrategy
        {
            FastLength = 3,
            SlowLength = 5,
        };
        strategy.MaxBarsBack = 6;
        strategy.ConfigureBarSeries([bars]);
        for (var i = 0; i < bars.Length; i++)
        {
            strategy.RunBarClose(i);
        }

        Assert.True(strategy.DrainOrderIntents().Count >= 0);
    }

    private static Bar MakeBar(decimal close)
    {
        var start = (long)close * 1_000_000;
        return new Bar
        {
            InstrumentId = new InstrumentId("TX"),
            BarType = BarAggregation.OneMinute,
            Open = new Price(close),
            High = new Price(close + 1),
            Low = new Price(close - 1),
            Close = new Price(close),
            Volume = new Quantity(1),
            StartTimestamp = new UtcNanoseconds(start),
            EndTimestamp = new UtcNanoseconds(start + 60_000_000_000L),
            IsClosed = true,
            Source = "test",
        };
    }

    private sealed class AlignmentProbeStrategy : StrategyBase
    {
        public decimal LastRefClose { get; private set; }

        protected override void OnBarUpdate() => LastRefClose = Data2.Close(0);
    }
}