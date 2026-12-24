using QuantTrading.Strategy;

[Strategy("sma-cross-script", "SMA Cross (script)", "Roslyn sample: SMA cross with optional Data2 filter.")]
public sealed class SmaCrossStrategy : StrategyBase
{
    [Parameter("FastLength", "Fast length", Default = 10, Min = 2, Max = 500)]
    public int FastLength { get; set; } = 10;

    [Parameter("SlowLength", "Slow length", Default = 30, Min = 3, Max = 2000)]
    public int SlowLength { get; set; } = 30;

    [Parameter("UseData2Filter", "Use Data2 filter", Default = 0)]
    public bool UseData2Filter { get; set; }

    public override int MaxBarsBack => System.Math.Max(SlowLength + 2, 50);

    protected override void OnBarUpdate()
    {
        if (Data1.Count < SlowLength + 2)
        {
            return;
        }

        var fast = SMA(i => Data1.Close(i), FastLength);
        var slow = SMA(i => Data1.Close(i), SlowLength);
        var fastPrev = SMA(i => Data1.Close(i + 1), FastLength);
        var slowPrev = SMA(i => Data1.Close(i + 1), SlowLength);

        if (UseData2Filter && Data(2).Count >= SlowLength)
        {
            var filterFast = SMA(i => Data(2).Close(i), FastLength);
            var filterSlow = SMA(i => Data(2).Close(i), SlowLength);
            if (filterFast < filterSlow)
            {
                ExitLong();
                ExitShort();
                return;
            }
        }

        if (CrossOver(fast, slow, fastPrev, slowPrev))
        {
            Buy();
            ExitShort();
        }
        else if (CrossUnder(fast, slow, fastPrev, slowPrev))
        {
            SellShort();
            ExitLong();
        }
    }
}