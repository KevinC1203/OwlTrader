namespace QuantTrading.Backtest.BarMode;

using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Domain;
using QuantTrading.Strategy;

public sealed record BarModeBacktestRequest
{
    public required StrategyBase Strategy { get; init; }

    public required BarDataSeriesConfig Data1 { get; init; }

    public required IReadOnlyList<BarDataSeriesConfig> ReferenceSeries { get; init; }

    public required UtcNanoseconds StartInclusive { get; init; }

    public required UtcNanoseconds EndExclusive { get; init; }

    public int? MaxLoadedBars { get; init; }

    public decimal InitialCapital { get; init; } = 1_000_000m;

    public decimal CommissionPerUnit { get; init; }

    public decimal SlippagePerUnit { get; init; }

    public decimal PointValueTwd { get; init; } = 200m;

    public int DefaultOrderQuantity { get; init; } = 1;

    public string InstrumentIdForFills { get; init; } = "TX";
}

public sealed record BarModeBacktestResult
{
    public required IReadOnlyList<Fill> Fills { get; init; }

    public required decimal RealizedPnL { get; init; }

    public required decimal TotalFees { get; init; }

    public required IReadOnlyList<string> Warnings { get; init; }
}

public sealed class BarModeStrategyBacktestEngine
{
    private readonly BarHistoricalLoader _loader;

    public BarModeStrategyBacktestEngine(BarHistoricalLoader loader) => _loader = loader;

    public Task<BarModeBacktestResult> RunAsync(
        BarModeBacktestRequest request,
        CancellationToken cancellationToken) =>
        LoadAndRunAsync(request, cancellationToken);

    public BarModeBacktestResult RunWithLoadedSeries(
        BarModeBacktestRequest request,
        IReadOnlyList<IReadOnlyList<Bar>> loaded) =>
        RunCore(request, loaded);

    private async Task<BarModeBacktestResult> LoadAndRunAsync(
        BarModeBacktestRequest request,
        CancellationToken cancellationToken)
    {
        var seriesConfigs = new List<BarDataSeriesConfig> { request.Data1 };
        seriesConfigs.AddRange(request.ReferenceSeries);

        var loaded = new List<IReadOnlyList<Bar>>();
        foreach (var cfg in seriesConfigs)
        {
            loaded.Add(await _loader.LoadAsync(
                cfg,
                request.StartInclusive,
                request.EndExclusive,
                request.MaxLoadedBars,
                cancellationToken).ConfigureAwait(false));
        }

        return RunCore(request, loaded);
    }

    private BarModeBacktestResult RunCore(
        BarModeBacktestRequest request,
        IReadOnlyList<IReadOnlyList<Bar>> loaded)
    {
        var data1 = loaded[0];
        var validation = StrategyBase.ValidateMaxBarsBack(request.Strategy.MaxBarsBack, data1.Count);
        if (!validation.IsValid)
        {
            throw new InvalidOperationException(validation.ErrorMessage);
        }

        request.Strategy.ConfigureBarSeries(loaded);
        var fills = new List<Fill>();
        decimal realized = 0m;
        decimal fees = 0m;
        var warnings = new List<string>();
        var position = 0;
        decimal entryPrice = 0m;
        var fillIndex = 0;
        var pendingNextBar = new List<(StrategyOrderIntent Intent, int Qty)>();

        for (var i = 0; i < data1.Count; i++)
        {
            var bar = data1[i];
            var slip = request.SlippagePerUnit / request.PointValueTwd;

            foreach (var pending in pendingNextBar)
            {
                ApplyIntentFill(
                    pending.Intent,
                    pending.Qty,
                    bar,
                    slip,
                    request,
                    ref position,
                    ref entryPrice,
                    ref realized,
                    ref fees,
                    ref fillIndex,
                    fills);
            }

            pendingNextBar.Clear();

            request.Strategy.RunBarClose(i);
            foreach (var intent in request.Strategy.DrainOrderIntents())
            {
                var qty = intent.Quantity > 0 ? intent.Quantity : request.DefaultOrderQuantity;
                if (intent.ActivatesNextBar)
                {
                    pendingNextBar.Add((intent, qty));
                    continue;
                }

                if (intent.ExecutionStyle != StrategyOrderExecutionStyle.MarketAtBarClose)
                {
                    ApplyIntentFill(
                        intent,
                        qty,
                        bar,
                        slip,
                        request,
                        ref position,
                        ref entryPrice,
                        ref realized,
                        ref fees,
                        ref fillIndex,
                        fills);
                    continue;
                }

                var barFills = ExecuteIntent(
                    intent,
                    qty,
                    bar,
                    request,
                    fillPriceOverride: null,
                    ref position,
                    ref entryPrice,
                    ref realized,
                    ref fees,
                    ref fillIndex);
                foreach (var fill in barFills)
                {
                    fills.Add(fill);
                }

                if (barFills.Count > 0)
                {
                    request.Strategy.ApplyVirtualFill(intent.Kind, qty, barFills[^1].Price.Value);
                }
            }
        }

        if (position != 0)
        {
            warnings.Add($"Backtest ended with open position {position}.");
        }

        return new BarModeBacktestResult
        {
            Fills = fills,
            RealizedPnL = realized,
            TotalFees = fees,
            Warnings = warnings,
        };
    }

    private static void ApplyIntentFill(
        StrategyOrderIntent intent,
        int qty,
        Bar bar,
        decimal slip,
        BarModeBacktestRequest request,
        ref int position,
        ref decimal entryPrice,
        ref decimal realized,
        ref decimal fees,
        ref int fillIndex,
        List<Fill> fills)
    {
        if (!BarModeIntrabarFillMatcher.TryFill(intent, bar, slip, out var fillPrice))
        {
            return;
        }

        var barFills = ExecuteIntent(
            intent,
            qty,
            bar,
            request,
            fillPriceOverride: fillPrice,
            ref position,
            ref entryPrice,
            ref realized,
            ref fees,
            ref fillIndex);
        foreach (var fill in barFills)
        {
            fills.Add(fill);
        }

        if (barFills.Count > 0)
        {
            request.Strategy.ApplyVirtualFill(intent.Kind, qty, barFills[^1].Price.Value);
        }
    }

    internal static IReadOnlyList<Fill> ExecuteIntent(
        StrategyOrderIntent intent,
        int qty,
        Bar bar,
        BarModeBacktestRequest request,
        decimal? fillPriceOverride,
        ref int position,
        ref decimal entryPrice,
        ref decimal realized,
        ref decimal fees,
        ref int fillIndex)
    {
        var slip = request.SlippagePerUnit / request.PointValueTwd;
        var fills = new List<Fill>();

        switch (intent.Kind)
        {
            case StrategyOrderActionKind.Buy:
                if (position < 0)
                {
                    var cover = Math.Abs(position);
                    var price = fillPriceOverride ?? bar.Close.Value + slip;
                    realized += (entryPrice - price) * cover * request.PointValueTwd;
                    AddFillLeg(ref fills, ref fees, ref fillIndex, intent, bar, request, OrderSide.Buy, cover, price, "cover-short");
                    position = 0;
                    entryPrice = 0m;
                }

                if (qty > 0)
                {
                    var price = fillPriceOverride ?? bar.Close.Value + slip;
                    if (position == 0)
                    {
                        entryPrice = price;
                    }

                    AddFillLeg(ref fills, ref fees, ref fillIndex, intent, bar, request, OrderSide.Buy, qty, price, "open-long");
                    position += qty;
                }

                break;
            case StrategyOrderActionKind.SellShort:
                if (position > 0)
                {
                    var closeLong = position;
                    var price = fillPriceOverride ?? bar.Close.Value - slip;
                    realized += (price - entryPrice) * closeLong * request.PointValueTwd;
                    AddFillLeg(ref fills, ref fees, ref fillIndex, intent, bar, request, OrderSide.Sell, closeLong, price, "close-long");
                    position = 0;
                    entryPrice = 0m;
                }

                if (qty > 0)
                {
                    var price = fillPriceOverride ?? bar.Close.Value - slip;
                    if (position == 0)
                    {
                        entryPrice = price;
                    }

                    AddFillLeg(ref fills, ref fees, ref fillIndex, intent, bar, request, OrderSide.Sell, qty, price, "open-short");
                    position -= qty;
                }

                break;
            case StrategyOrderActionKind.ExitLong:
                var longQty = Math.Min(qty, Math.Max(position, 0));
                if (longQty <= 0)
                {
                    return fills;
                }

                {
                    var price = fillPriceOverride ?? bar.Close.Value - slip;
                    realized += (price - entryPrice) * longQty * request.PointValueTwd;
                    AddFillLeg(ref fills, ref fees, ref fillIndex, intent, bar, request, OrderSide.Sell, longQty, price, "exit-long");
                    position -= longQty;
                    if (position == 0)
                    {
                        entryPrice = 0m;
                    }
                }

                break;
            case StrategyOrderActionKind.ExitShort:
                var shortQty = Math.Min(qty, Math.Max(-position, 0));
                if (shortQty <= 0)
                {
                    return fills;
                }

                {
                    var price = fillPriceOverride ?? bar.Close.Value + slip;
                    realized += (entryPrice - price) * shortQty * request.PointValueTwd;
                    AddFillLeg(ref fills, ref fees, ref fillIndex, intent, bar, request, OrderSide.Buy, shortQty, price, "exit-short");
                    position += shortQty;
                    if (position == 0)
                    {
                        entryPrice = 0m;
                    }
                }

                break;
        }

        return fills;
    }

    private static void AddFillLeg(
        ref List<Fill> fills,
        ref decimal fees,
        ref int fillIndex,
        StrategyOrderIntent intent,
        Bar bar,
        BarModeBacktestRequest request,
        OrderSide side,
        int executedQty,
        decimal fillPrice,
        string legTag)
    {
        if (executedQty <= 0)
        {
            return;
        }

        var commission = request.CommissionPerUnit * executedQty;
        fees += commission;
        fills.Add(new Fill
        {
            FillId = new FillId($"bar-{fillIndex}-{intent.Kind}-{legTag}"),
            OrderId = new OrderId($"bar-order-{fillIndex}-{legTag}"),
            InstrumentId = new InstrumentId(request.InstrumentIdForFills),
            Price = new Price(fillPrice),
            Quantity = new Quantity(executedQty),
            Side = side,
            Commission = new Money(commission),
            Currency = "TWD",
            EventTimestamp = bar.EndTimestamp,
            ReceiveTimestamp = bar.EndTimestamp,
        });
        fillIndex++;
    }
}