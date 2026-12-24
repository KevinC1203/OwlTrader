using QuantTrading.Strategy;

[Strategy("tx-trend-atr", "台指期趨勢 ATR 停損停利", "EMA 趨勢交叉進場，ATR 倍數停損/停利與最大持有 K 數出場。")]
public sealed class TxTrendAtrStrategy : StrategyBase
{
    [Parameter("FastEmaLength", "快 EMA 週期", Default = 9, Min = 3, Max = 50)]
    public int FastEmaLength { get; set; } = 9;

    [Parameter("SlowEmaLength", "慢 EMA 週期", Default = 26, Min = 10, Max = 120)]
    public int SlowEmaLength { get; set; } = 26;

    [Parameter("AtrLength", "ATR 週期", Default = 14, Min = 5, Max = 50)]
    public int AtrLength { get; set; } = 14;

    [Parameter("StopLossAtr", "停損 ATR 倍數", Default = 1.5, Min = 0.5, Max = 5.0)]
    public double StopLossAtr { get; set; } = 1.5;

    [Parameter("TakeProfitAtr", "停利 ATR 倍數", Default = 3.0, Min = 1.0, Max = 8.0)]
    public double TakeProfitAtr { get; set; } = 3.0;

    [Parameter("MaxHoldBars", "最大持有 K 數", Default = 48, Min = 5, Max = 200)]
    public int MaxHoldBars { get; set; } = 48;

    [Parameter("OrderQty", "下單口數", Default = 1, Min = 1, Max = 10)]
    public int OrderQty { get; set; } = 1;

    private int _entryBarIndex = -1;

    public override int MaxBarsBack =>
        System.Math.Max(System.Math.Max(FastEmaLength, SlowEmaLength), AtrLength) + 5;

    protected override void Initialize() => _entryBarIndex = -1;

    protected override void OnBarUpdate()
    {
        if (FastEmaLength >= SlowEmaLength)
        {
            return;
        }

        var minBars = System.Math.Max(SlowEmaLength, AtrLength) + 2;
        if (Data1.Count < minBars)
        {
            return;
        }

        var fast = EMA(i => Data1.Close(i), FastEmaLength);
        var slow = EMA(i => Data1.Close(i), SlowEmaLength);
        var fastPrev = EMA(i => Data1.Close(i + 1), FastEmaLength);
        var slowPrev = EMA(i => Data1.Close(i + 1), SlowEmaLength);
        var atr = ATR(Data1, AtrLength);
        var atrReady = atr > 0d;
        var entryPrice = EntryPrice;
        var heldBars = _entryBarIndex >= 0 ? Data1.CurrentBar - _entryBarIndex : 0;
        var stopDistance = atrReady ? (decimal)(StopLossAtr * atr) : 0m;
        var takeDistance = atrReady ? (decimal)(TakeProfitAtr * atr) : 0m;

        if (MarketPosition > 0)
        {
            ManageLong(entryPrice, stopDistance, takeDistance, atrReady, heldBars, fast, slow, fastPrev, slowPrev);
            return;
        }

        if (MarketPosition < 0)
        {
            ManageShort(entryPrice, stopDistance, takeDistance, atrReady, heldBars, fast, slow, fastPrev, slowPrev);
            return;
        }

        if (!atrReady)
        {
            return;
        }

        _entryBarIndex = -1;
        if (CrossOver(fast, slow, fastPrev, slowPrev))
        {
            Buy(OrderQty);
            _entryBarIndex = Data1.CurrentBar;
        }
        else if (CrossUnder(fast, slow, fastPrev, slowPrev))
        {
            SellShort(OrderQty);
            _entryBarIndex = Data1.CurrentBar;
        }
    }

    private void ManageLong(
        decimal entryPrice,
        decimal stopDistance,
        decimal takeDistance,
        bool atrStopsEnabled,
        int heldBars,
        double fast,
        double slow,
        double fastPrev,
        double slowPrev)
    {
        if (atrStopsEnabled)
        {
            var stop = entryPrice - stopDistance;
            if (Data1.Close(0) <= stop || Data1.Low(0) <= stop)
            {
                ExitLong(label: "stop-loss");
                _entryBarIndex = -1;
                return;
            }

            var target = entryPrice + takeDistance;
            if (Data1.Close(0) >= target || Data1.High(0) >= target)
            {
                ExitLong(label: "take-profit");
                _entryBarIndex = -1;
                return;
            }
        }

        if (heldBars >= MaxHoldBars)
        {
            ExitLong(label: "time-exit");
            _entryBarIndex = -1;
            return;
        }

        if (CrossUnder(fast, slow, fastPrev, slowPrev))
        {
            SellShort(OrderQty, "reversal");
            _entryBarIndex = Data1.CurrentBar;
        }
    }

    private void ManageShort(
        decimal entryPrice,
        decimal stopDistance,
        decimal takeDistance,
        bool atrStopsEnabled,
        int heldBars,
        double fast,
        double slow,
        double fastPrev,
        double slowPrev)
    {
        if (atrStopsEnabled)
        {
            var stop = entryPrice + stopDistance;
            if (Data1.Close(0) >= stop || Data1.High(0) >= stop)
            {
                ExitShort(label: "stop-loss");
                _entryBarIndex = -1;
                return;
            }

            var target = entryPrice - takeDistance;
            if (Data1.Close(0) <= target || Data1.Low(0) <= target)
            {
                ExitShort(label: "take-profit");
                _entryBarIndex = -1;
                return;
            }
        }

        if (heldBars >= MaxHoldBars)
        {
            ExitShort(label: "time-exit");
            _entryBarIndex = -1;
            return;
        }

        if (CrossOver(fast, slow, fastPrev, slowPrev))
        {
            Buy(OrderQty, "reversal");
            _entryBarIndex = Data1.CurrentBar;
        }
    }
}