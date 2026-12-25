[Strategy("tx-trend-atr", "台指期趨勢 ATR 停損停利", "EMA 趨勢交叉進場，ATR 倍數停損/停利與最大持有 K 數出場。")]
public sealed class TxTrendAtrStrategy : StrategyBase
{
    [Param("快 EMA 週期")] public int FastEmaLength { get; set; } = 9;

    [Param("慢 EMA 週期")] public int SlowEmaLength { get; set; } = 26;

    [Param("ATR 週期")] public int AtrLength { get; set; } = 14;

    [Param("停損 ATR 倍數")] public double StopLossAtr { get; set; } = 1.5;

    [Param("停利 ATR 倍數")] public double TakeProfitAtr { get; set; } = 3.0;

    [Param("最大持有 K 數")] public int MaxHoldBars { get; set; } = 48;

    [Param("下單口數")] public int OrderQty { get; set; } = 1;

    public override int MaxBarsBack =>
        System.Math.Max(System.Math.Max(FastEmaLength, SlowEmaLength), AtrLength) + 5;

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

        var fast = EMA(Close, FastEmaLength);
        var slow = EMA(Close, SlowEmaLength);
        var atr = ATR(AtrLength);
        var atrReady = atr > 0d;

        if (MarketPosition != 0)
        {
            if (atrReady)
            {
                SetStopLoss(StopLossAtr * atr);
                SetProfitTarget(TakeProfitAtr * atr);
            }

            if (BarsSinceEntry >= MaxHoldBars)
            {
                ExitAll("time-exit");
                return;
            }

            if (MarketPosition > 0 && CrossUnder(fast, slow))
            {
                SellShort(OrderQty, "reversal");
            }
            else if (MarketPosition < 0 && CrossOver(fast, slow))
            {
                Buy(OrderQty, "reversal");
            }

            return;
        }

        if (!atrReady)
        {
            return;
        }

        if (CrossOver(fast, slow))
        {
            Buy(OrderQty);
        }
        else if (CrossUnder(fast, slow))
        {
            SellShort(OrderQty);
        }
    }
}