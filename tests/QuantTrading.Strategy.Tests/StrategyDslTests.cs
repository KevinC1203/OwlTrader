namespace QuantTrading.Strategy.Tests;

using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy;
using QuantTrading.Strategy.BuiltIn;
using QuantTrading.Strategy.Roslyn;

public sealed class StrategyDslTests
{
    [Fact]
    public void REQ_Dsl_AC01_SeriesIndexingAndImplicitConversion()
    {
        var bars = BuildRampBars(30);
        var probe = new SeriesProbeStrategy();
        probe.MaxBarsBack = 5;
        probe.ConfigureBarSeries([bars]);
        probe.RunBarClose(29);
        Assert.Equal((double)bars[29].Close.Value, probe.LastClose0);
        Assert.Equal((double)bars[28].Close.Value, probe.LastClose1);
    }

    [Fact]
    public void REQ_Dsl_AC02_IndicatorSeriesAndCrossHelpers()
    {
        var bars = BuildRampBars(40);
        var probe = new CrossProbeStrategy { Fast = 3, Slow = 6 };
        probe.MaxBarsBack = 8;
        probe.ConfigureBarSeries([bars]);
        for (var i = 0; i < bars.Length; i++)
        {
            probe.RunBarClose(i);
        }

        Assert.True(probe.LastFast > 0 && probe.LastSlow > 0);
        _ = probe.UsedCrossHelper;
    }

    [Fact]
    public void REQ_Dsl_AC03b_RestoredPosition_EnablesManagedExitsAndBarsSinceEntry()
    {
        var bars = BuildStoppableLongBars();
        var probe = new ManagedExitProbeStrategy { ArmBeforeEntry = true };
        probe.MaxBarsBack = 5;
        probe.ConfigureBarSeries([bars]);
        for (var i = 0; i < bars.Length - 1; i++)
        {
            probe.RunBarClose(i);
        }

        probe.RestoreSignalPosition(1, 108m);
        var labels = new List<string>();
        var last = bars.Length - 1;
        probe.RunBarClose(last);
        Assert.True(probe.BarsSinceEntry >= 1);
        foreach (var intent in probe.DrainIntents(labels))
        {
            probe.ApplyVirtualFill(intent.Kind, intent.Quantity, bars[last].Close.Value);
        }

        Assert.Contains(labels, l => l == "stop-loss");
    }

    [Fact]
    public void REQ_Dsl_AC03_BarsSinceEntryAndManagedStops()
    {
        var bars = BuildStoppableLongBars();
        var probe = new ManagedExitProbeStrategy { ArmBeforeEntry = true };
        probe.MaxBarsBack = 5;
        probe.ConfigureBarSeries([bars]);
        var labels = new List<string>();
        for (var i = 0; i < bars.Length; i++)
        {
            probe.RunBarClose(i);
            foreach (var intent in probe.DrainIntents(labels))
            {
                probe.ApplyVirtualFill(intent.Kind, intent.Quantity, bars[i].Close.Value);
            }
        }

        Assert.Contains(labels, l => l == "stop-loss");
        Assert.True(probe.MaxBarsSinceEntry >= 1);
    }

    [Fact]
    public void REQ_Dsl_AC04_ParamDiscoveryWithoutOptimizationBounds()
    {
        var parameters = StrategyParameterDiscovery.DiscoverParameters(typeof(ParamOnlyStrategy));
        var fast = Assert.Single(parameters, p => p.Name == "Fast");
        Assert.Equal("快線", fast.DisplayName);
        Assert.Equal("9", fast.DefaultValue);
        Assert.Null(fast.Min);
        Assert.Null(fast.Max);
        Assert.Null(fast.Step);
    }

    [Fact]
    public void REQ_Dsl_AC05_OmittedStrategyAttribute_InfersKebabId()
    {
        Assert.Equal("sma-cross-lite", StrategyBase.ResolveStrategyId(typeof(SmaCrossLiteStrategy)));
    }

    [Fact]
    public void REQ_Dsl_AC06_RoslynLoadsMinimalScriptWithoutUsings()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"owl-dsl-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var loader = new RoslynStrategyLoader(dir);
        var source = """
            public sealed class MiniCross : StrategyBase
            {
                [Param] public int Fast { get; set; } = 5;
                protected override void OnBarUpdate() { var f = EMA(Close, Fast); }
            }
            """;
        var ok = loader.CompileSource("MiniCross.cs", source);
        Assert.True(ok.Success, string.Join("; ", ok.Diagnostics.Select(d => d.Message)));
        Assert.Equal("mini-cross", ok.Types[0].StrategyId);
    }

    [Fact]
    public void REQ_Dsl_AC07_RoslynSyntaxError_KeepsUserLineNumbers()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"owl-dsl-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var loader = new RoslynStrategyLoader(dir);
        var source = """
            public sealed class Broken : StrategyBase
            {
                protected override void OnBarUpdate() { broken(
            }
            """;
        var result = loader.CompileSource("Broken.cs", source);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Line == 3);
    }

    [Fact]
    public void REQ_Dsl_AC08_BuiltInSmaCrossStillCompiles()
    {
        var bars = Enumerable.Range(1, 60).Select(i => MakeBar(i * 10m)).ToArray();
        var strategy = new SmaCrossStrategy { FastLength = 3, SlowLength = 5 };
        strategy.MaxBarsBack = 6;
        strategy.ConfigureBarSeries([bars]);
        for (var i = 0; i < bars.Length; i++)
        {
            strategy.RunBarClose(i);
        }

        _ = strategy.DrainOrderIntents();
    }

    private static Bar[] BuildRampBars(int count)
    {
        return Enumerable.Range(0, count)
            .Select(i => MakeBar(10m + i))
            .ToArray();
    }

    private static Bar[] BuildStoppableLongBars()
    {
        var list = new List<Bar>();
        for (var i = 0; i < 8; i++)
        {
            list.Add(MakeBar(100m + i));
        }

        list.Add(MakeBar(108m, high: 110m, low: 107m));
        list.Add(MakeBar(104m, high: 105m, low: 100m));
        return list.ToArray();
    }

    private static Bar MakeBar(decimal close, decimal? high = null, decimal? low = null)
    {
        var start = (long)close * 1_000_000;
        return new Bar
        {
            InstrumentId = new InstrumentId("TX"),
            BarType = BarAggregation.OneMinute,
            Open = new Price(close),
            High = new Price(high ?? close + 1),
            Low = new Price(low ?? close - 1),
            Close = new Price(close),
            Volume = new Quantity(1),
            StartTimestamp = new UtcNanoseconds(start),
            EndTimestamp = new UtcNanoseconds(start + 60_000_000_000L),
            IsClosed = true,
            Source = "test",
        };
    }

    private sealed class SeriesProbeStrategy : StrategyBase
    {
        public double LastClose0 { get; private set; }

        public double LastClose1 { get; private set; }

        protected override void OnBarUpdate()
        {
            LastClose0 = Close;
            LastClose1 = Close[1];
        }
    }

    private sealed class CrossProbeStrategy : StrategyBase
    {
        public int Fast { get; set; } = 3;

        public int Slow { get; set; } = 6;

        public double LastFast { get; private set; }

        public double LastSlow { get; private set; }

        public bool UsedCrossHelper { get; private set; }

        protected override void OnBarUpdate()
        {
            if (Data1.Count < Slow + 2)
            {
                return;
            }

            var fast = EMA(Close, Fast);
            var slow = EMA(Close, Slow);
            LastFast = fast;
            LastSlow = slow;
            UsedCrossHelper = CrossOver(fast, slow) || CrossUnder(fast, slow) || UsedCrossHelper;
        }
    }

    private sealed class ManagedExitProbeStrategy : StrategyBase
    {
        public bool ArmBeforeEntry { get; init; }

        public int MaxBarsSinceEntry { get; private set; }

        public IReadOnlyList<StrategyOrderIntent> DrainIntents(ICollection<string> labels)
        {
            var intents = DrainOrderIntents();
            foreach (var intent in intents)
            {
                if (intent.Label is not null)
                {
                    labels.Add(intent.Label);
                }
            }

            return intents;
        }

        protected override void OnBarUpdate()
        {
            if (ArmBeforeEntry)
            {
                SetStopLoss(5);
            }

            if (MarketPosition == 0 && Data1.Count >= 9)
            {
                Buy(1);
                return;
            }

            if (MarketPosition != 0)
            {
                MaxBarsSinceEntry = Math.Max(MaxBarsSinceEntry, BarsSinceEntry);
            }
        }
    }

    private sealed class ParamOnlyStrategy : StrategyBase
    {
        [Param("快線")]
        public int Fast { get; set; } = 9;

        protected override void OnBarUpdate()
        {
        }
    }

    private sealed class SmaCrossLiteStrategy : StrategyBase
    {
        protected override void OnBarUpdate()
        {
        }
    }
}