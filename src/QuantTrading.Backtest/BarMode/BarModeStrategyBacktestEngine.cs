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

        for (var i = 0; i < data1.Count; i++)
        {
            request.Strategy.RunBarClose(i);
            foreach (var intent in request.Strategy.DrainOrderIntents())
            {
                var qty = intent.Quantity > 0 ? intent.Quantity : request.DefaultOrderQuantity;
                var fill = TryFill(
                    intent,
                    qty,
                    data1[i],
                    request,
                    ref position,
                    ref entryPrice,
                    ref realized,
                    ref fees,
                    fillIndex);
                if (fill is null)
                {
                    continue;
                }

                fills.Add(fill);
                fillIndex++;
                request.Strategy.ApplyVirtualFill(intent.Kind, qty, fill.Price.Value);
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

    private static Fill? TryFill(
        StrategyOrderIntent intent,
        int qty,
        Bar bar,
        BarModeBacktestRequest request,
        ref int position,
        ref decimal entryPrice,
        ref decimal realized,
        ref decimal fees,
        int fillIndex)
    {
        var slipPrice = request.SlippagePerUnit / request.PointValueTwd;
        var commission = request.CommissionPerUnit * qty;
        fees += commission;

        var side = intent.Kind switch
        {
            StrategyOrderActionKind.Buy => OrderSide.Buy,
            StrategyOrderActionKind.ExitShort => OrderSide.Buy,
            StrategyOrderActionKind.SellShort => OrderSide.Sell,
            StrategyOrderActionKind.ExitLong => OrderSide.Sell,
            _ => OrderSide.Buy,
        };

        var price = side == OrderSide.Buy ? bar.Close.Value + slipPrice : bar.Close.Value - slipPrice;
        var executedQty = qty;

        switch (intent.Kind)
        {
            case StrategyOrderActionKind.Buy:
                if (position < 0)
                {
                    var cover = Math.Min(qty, Math.Abs(position));
                    realized += (entryPrice - price) * cover * request.PointValueTwd;
                    position += cover;
                    executedQty = cover;
                    qty -= cover;
                }

                if (qty > 0 && position >= 0)
                {
                    if (position == 0)
                    {
                        entryPrice = price;
                    }

                    position += qty;
                    executedQty = intent.Kind == StrategyOrderActionKind.Buy && position < qty ? qty : Math.Max(executedQty, qty);
                }

                break;
            case StrategyOrderActionKind.SellShort:
                if (position > 0)
                {
                    var close = Math.Min(qty, position);
                    realized += (price - entryPrice) * close * request.PointValueTwd;
                    position -= close;
                    executedQty = close;
                    qty -= close;
                }

                if (qty > 0 && position <= 0)
                {
                    if (position == 0)
                    {
                        entryPrice = price;
                    }

                    position -= qty;
                }

                break;
            case StrategyOrderActionKind.ExitLong:
                executedQty = Math.Min(qty, Math.Max(position, 0));
                if (executedQty <= 0)
                {
                    return null;
                }

                realized += (price - entryPrice) * executedQty * request.PointValueTwd;
                position -= executedQty;
                if (position == 0)
                {
                    entryPrice = 0;
                }

                break;
            case StrategyOrderActionKind.ExitShort:
                executedQty = Math.Min(qty, Math.Max(-position, 0));
                if (executedQty <= 0)
                {
                    return null;
                }

                realized += (entryPrice - price) * executedQty * request.PointValueTwd;
                position += executedQty;
                if (position == 0)
                {
                    entryPrice = 0;
                }

                break;
        }

        if (executedQty <= 0)
        {
            return null;
        }

        return new Fill
        {
            FillId = new FillId($"bar-{fillIndex}-{intent.Kind}"),
            OrderId = new OrderId($"bar-order-{fillIndex}"),
            InstrumentId = new InstrumentId(request.InstrumentIdForFills),
            Price = new Price(price),
            Quantity = new Quantity(executedQty),
            Side = side,
            Commission = new Money(commission),
            Currency = "TWD",
            EventTimestamp = bar.EndTimestamp,
            ReceiveTimestamp = bar.EndTimestamp,
        };
    }
}