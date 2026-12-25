namespace QuantTrading.Strategy.Tests;

using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy;

public sealed class StrategyBuiltinIndicatorsTests
{
    [Fact]
    public void REQ_Indicators_AC01_StdDevAndRoc_Reference()
    {
        decimal Series(int i) => i switch
        {
            0 => 10m,
            1 => 12m,
            2 => 11m,
            3 => 13m,
            _ => 10m,
        };

        var std = StrategyIndicators.StdDev(Series, 3);
        var mean = (10d + 12d + 11d) / 3d;
        var expectedStd = Math.Sqrt(((10 - mean) * (10 - mean) + (12 - mean) * (12 - mean) + (11 - mean) * (11 - mean)) / 3d);
        Assert.Equal(expectedStd, std, 6);

        var roc = StrategyIndicators.ROC(Series, 2);
        Assert.Equal((10d - 11d) / 11d * 100d, roc, 6);
    }

    [Fact]
    public void REQ_Indicators_AC02_RsiWilder_Period3_Reference()
    {
        decimal[] closes = [44m, 44.34m, 44.09m, 43.61m, 44.33m, 44.83m, 45.10m, 45.42m, 45.84m];
        decimal Series(int i) => closes[Math.Min(i, closes.Length - 1)];

        var rsi = StrategyIndicators.RSI(Series, 3);
        var seed = StrategyIndicators.RSIAt(Series, 3, 0);
        Assert.Equal(seed, rsi, 6);
        Assert.InRange(rsi, 40d, 80d);
    }

    [Fact]
    public void REQ_Indicators_AC03_Macd_Bollinger_Stochastic()
    {
        var bars = BuildBars(60, 100m, 0.5m);
        var series = new BarSeries(bars);
        series.SetCurrentIndex(bars.Length - 1);

        var macd = StrategyIndicators.MACD(i => series.Close(i), 3, 6, 3);
        Assert.True(macd.Macd is double and not double.NaN);

        var bb = StrategyIndicators.BollingerBands(i => series.Close(i), 5, 2d);
        Assert.True(bb.Upper >= bb.Middle && bb.Middle >= bb.Lower);

        var st = StrategyIndicators.Stochastic(series, 5, 3, 3);
        Assert.InRange(st.K, 0d, 100d);
        Assert.InRange(st.D, 0d, 100d);
    }

    [Fact]
    public void REQ_Indicators_AC04_VwapSessionReset()
    {
        var day1 = new DateTimeOffset(2025, 6, 2, 1, 0, 0, TimeSpan.Zero);
        var day2 = day1.AddDays(1);
        var bars = new[]
        {
            MakeBar(day1, 100m, 10m),
            MakeBar(day1.AddHours(1), 102m, 20m),
            MakeBar(day2, 110m, 5m),
        };
        var series = new BarSeries(bars);
        series.SetCurrentIndex(2);
        var vwap0 = StrategyIndicators.VWAPAt(series, 0);
        var vwap1 = StrategyIndicators.VWAPAt(series, 1);
        Assert.NotEqual(vwap0, vwap1);
        Assert.Equal(110d, vwap0, 3);
    }

    [Fact]
    public void REQ_Indicators_AC05_StrategyBaseWrappers()
    {
        var bars = BuildBars(80, 50m, 1m);
        var probe = new IndicatorProbeStrategy();
        probe.MaxBarsBack = 10;
        probe.ConfigureBarSeries([bars]);
        probe.RunBarClose(bars.Length - 1);
        Assert.True(probe.Rsi > 0);
        Assert.True(probe.Vwap > 0);
        Assert.True(probe.Macd.Macd != 0 || probe.Macd.Signal != 0);
    }

    private static Bar[] BuildBars(int count, decimal start, decimal step)
    {
        var bars = new Bar[count];
        for (var i = 0; i < count; i++)
        {
            var close = start + (step * i);
            bars[i] = MakeBar(DateTimeOffset.UtcNow.AddMinutes(i), close, 1m);
        }

        return bars;
    }

    private static Bar MakeBar(DateTimeOffset end, decimal close, decimal volume)
    {
        var ns = end.ToUnixTimeMilliseconds() * 1_000_000L;
        return new Bar
        {
            InstrumentId = new InstrumentId("TX"),
            BarType = BarAggregation.OneMinute,
            Open = new Price(close - 0.5m),
            High = new Price(close + 1m),
            Low = new Price(close - 1m),
            Close = new Price(close),
            Volume = new Quantity(volume),
            StartTimestamp = new UtcNanoseconds(ns - 60_000_000_000L),
            EndTimestamp = new UtcNanoseconds(ns),
            IsClosed = true,
            Source = "test",
        };
    }

    private sealed class IndicatorProbeStrategy : StrategyBase
    {
        public double Rsi { get; private set; }

        public double Vwap { get; private set; }

        public MacdValue Macd { get; private set; }

        protected override void OnBarUpdate()
        {
            Rsi = RSI(14);
            Vwap = VWAP();
            Macd = MACD(5, 10, 3);
        }
    }
}