namespace QuantTrading.Strategy.BuiltIn;

using System.Globalization;
using QuantTrading.Domain;

[Strategy(
    "calendar-spread-scanner",
    "跨月價差掃描（範本）",
    "監控 TAIFEX 原生跨月價差五檔與最優報價，當賣一價與點差符合門檻時送出原生跨月價差限價單。")]
public sealed class CalendarSpreadScannerStrategy : ScannerStrategyBase
{
    private static readonly IReadOnlyList<ScannerColumnDefinition> Columns =
    [
        new ScannerColumnDefinition("spreadWidth", "點差", "right"),
        new ScannerColumnDefinition("midPrice", "中價", "right"),
        new ScannerColumnDefinition("entryGap", "距進場", "right"),
    ];

    [Parameter("EntryBidThreshold", "進場價差門檻", Default = -10, Min = -1000, Max = 1000, Step = 0.5)]
    public decimal EntryBidThreshold { get; set; } = -10m;

    [Parameter("ExitAskThreshold", "出場價差門檻", Default = -5, Min = -1000, Max = 1000, Step = 0.5)]
    public decimal ExitAskThreshold { get; set; } = -5m;

    [Parameter("MaxSpreadWidth", "最大允許點差", Default = 5, Min = 0, Max = 1000, Step = 0.5)]
    public decimal MaxSpreadWidth { get; set; } = 5m;

    [Parameter("OrderLots", "每筆下單口數", Default = 1, Min = 1, Max = 100, Step = 1)]
    public int OrderLots { get; set; } = 1;

    [Parameter("MaxOpenSymbols", "最大同時持有標的數", Default = 5, Min = 1, Max = 100, Step = 1)]
    public int MaxOpenSymbols { get; set; } = 5;

    public override IReadOnlyList<ScannerColumnDefinition> DeclareColumns() => Columns;

    public override void OnStart(IScannerStrategyContext context)
    {
        base.OnStart(context);
        Context.Log(
            StrategyLogLevel.Information,
            string.Create(
                CultureInfo.InvariantCulture,
                $"CalendarSpreadScannerStrategy started (Entry<={EntryBidThreshold}, Exit>={ExitAskThreshold}, MaxWidth<={MaxSpreadWidth}, Lots={OrderLots}, MaxOpen={MaxOpenSymbols})."));
    }

    public override void OnQuote(InstrumentId symbol, QuoteTick quote)
    {
        ArgumentNullException.ThrowIfNull(quote);
        if (!HasContext)
        {
            return;
        }

        var bid = quote.BidPrice.Value;
        var ask = quote.AskPrice.Value;
        var spreadWidth = ask - bid;
        var midPrice = (bid + ask) / 2m;
        var entryGap = ask - EntryBidThreshold;

        var customColumns = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["spreadWidth"] = spreadWidth.ToString("0.####", CultureInfo.InvariantCulture),
            ["midPrice"] = midPrice.ToString("0.####", CultureInfo.InvariantCulture),
            ["entryGap"] = entryGap.ToString("0.####", CultureInfo.InvariantCulture),
        };

        var position = Context.GetPosition(symbol);
        var workingOrders = Context.GetWorkingOrders(symbol);

        if (workingOrders.Count > 0)
        {
            Context.SetRowState(symbol, ScannerSignalState.Working, "已有有效掛單", customColumns);
            return;
        }

        if (quote.BidSize.Value <= 0m || quote.AskSize.Value <= 0m)
        {
            var idleState = position.NetQuantity != 0 ? ScannerSignalState.InPosition : ScannerSignalState.Watching;
            Context.SetRowState(symbol, idleState, "單邊無量", customColumns);
            return;
        }

        if (spreadWidth < 0m || spreadWidth > MaxSpreadWidth)
        {
            var state = position.NetQuantity != 0 ? ScannerSignalState.InPosition : ScannerSignalState.Watching;
            var reason = spreadWidth < 0m
                ? "報價異常"
                : string.Create(CultureInfo.InvariantCulture, $"點差過寬 ({spreadWidth:0.####} > {MaxSpreadWidth:0.####})");
            Context.SetRowState(symbol, state, reason, customColumns);
            return;
        }

        if (position.NetQuantity > 0)
        {
            if (bid >= ExitAskThreshold)
            {
                Context.SubmitSpreadLimitOrder(
                    symbol,
                    OrderSide.Sell,
                    bid,
                    position.NetQuantity,
                    TimeInForce.ImmediateOrCancel,
                    "exit-long-spread");
                Context.SetRowState(
                    symbol,
                    ScannerSignalState.Triggered,
                    string.Create(CultureInfo.InvariantCulture, $"出場觸發 Bid={bid:0.####} >= {ExitAskThreshold:0.####}"),
                    customColumns);
                return;
            }

            Context.SetRowState(symbol, ScannerSignalState.InPosition, "持倉監控中", customColumns);
            return;
        }

        if (position.NetQuantity == 0 && OrderLots > 0 && ask <= EntryBidThreshold)
        {
            if (CountActiveSymbols() >= MaxOpenSymbols)
            {
                Context.SetRowState(symbol, ScannerSignalState.Watching, "已達最大同時持有標的數", customColumns);
                return;
            }

            Context.SubmitSpreadLimitOrder(
                symbol,
                OrderSide.Buy,
                ask,
                OrderLots,
                TimeInForce.ImmediateOrCancel,
                "entry-long-spread");
            Context.SetRowState(
                symbol,
                ScannerSignalState.Triggered,
                string.Create(CultureInfo.InvariantCulture, $"進場觸發 Ask={ask:0.####} <= {EntryBidThreshold:0.####}"),
                customColumns);
            return;
        }

        Context.SetRowState(symbol, ScannerSignalState.Watching, "監控中", customColumns);
    }

    public override void OnOrderEvent(OrderEvent orderEvent)
    {
        ArgumentNullException.ThrowIfNull(orderEvent);
        if (!HasContext)
        {
            return;
        }

        if (orderEvent.Kind is OrderEventKind.Filled or OrderEventKind.Rejected or OrderEventKind.Canceled)
        {
            Context.Log(
                orderEvent.Kind == OrderEventKind.Rejected ? StrategyLogLevel.Warning : StrategyLogLevel.Information,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Order {orderEvent.Order.ClientOrderId} ({orderEvent.Order.InstrumentId}) -> {orderEvent.Kind}: {orderEvent.Reason ?? "ok"}"));
        }
    }

    private int CountActiveSymbols()
    {
        var count = 0;
        foreach (var candidate in Context.Universe)
        {
            if (Context.GetPosition(candidate).NetQuantity != 0 || Context.GetWorkingOrders(candidate).Count > 0)
            {
                count++;
            }
        }

        return count;
    }
}
