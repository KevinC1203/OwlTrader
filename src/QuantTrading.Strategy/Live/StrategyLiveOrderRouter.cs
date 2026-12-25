namespace QuantTrading.Strategy.Live;

using QuantTrading.Domain;
using QuantTrading.Strategy.Execution;
using QuantTrading.TradingCalendar;

public sealed class StrategyLiveOrderRouter
{
    private readonly StrategyOrderRouterContext _context;
    private readonly ContinuousContractResolver _continuousResolver;
    private readonly OrderSymbolMapper _symbolMapper;
    private readonly VirtualPositionManager _virtualPositions;
    private readonly Func<OrderRequest, CancellationToken, Task<StrategyOrderSubmitResult>> _submitOrder;
    private readonly Func<string, DateOnly, string?>? _customContinuousResolver;

    public StrategyLiveOrderRouter(
        StrategyOrderRouterContext context,
        TaifexContractRollover rollover,
        VirtualPositionManager virtualPositions,
        Func<OrderRequest, CancellationToken, Task<StrategyOrderSubmitResult>> submitOrder,
        Func<string, DateOnly, string?>? customContinuousResolver = null)
    {
        _context = context;
        _customContinuousResolver = customContinuousResolver;
        _continuousResolver = new ContinuousContractResolver(rollover, context.RolloverDaysBeforeSettlement);
        _symbolMapper = new OrderSymbolMapper(new OrderSymbolMapping(
            context.SignalInstrumentId,
            context.ExecutionInstrumentId ?? string.Empty,
            context.QuantityMultiplier));
        _virtualPositions = virtualPositions;
        _submitOrder = submitOrder;
    }

    public VirtualPositionManager VirtualPositions => _virtualPositions;

    public async Task<IReadOnlyList<string>> RouteIntentsAsync(
        string strategyEntryId,
        StrategyBase strategy,
        IReadOnlyList<StrategyOrderIntent> intents,
        decimal referencePrice,
        DateOnly tradingDay,
        CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        foreach (var intent in intents)
        {
            var currentSignalQty = _context.VirtualPositionManagementEnabled
                ? _virtualPositions.Get(strategyEntryId).NetQuantity
                : strategy.CurrentContracts;
            var targetSignalQty = ComputeTargetSignalQuantity(intent, currentSignalQty);
            var signalDelta = targetSignalQty - currentSignalQty;
            if (signalDelta == 0)
            {
                continue;
            }

            var execSymbol = ResolveExecutionSymbol(tradingDay);
            var execQty = _symbolMapper.MapQuantity(Math.Abs(signalDelta));
            if (execQty <= 0)
            {
                continue;
            }

            var side = signalDelta > 0 ? OrderSide.Buy : OrderSide.Sell;
            var request = new OrderRequest
            {
                InstrumentId = new InstrumentId(execSymbol),
                Side = side,
                OrderType = OrderType.Market,
                Quantity = new Quantity(execQty),
                LimitPrice = null,
                TimeInForce = TimeInForce.ImmediateOrCancel,
                StrategyId = _context.StrategyId,
                AccountId = _context.AccountId,
                ClientOrderId = new ClientOrderId($"live-{strategyEntryId}-{Guid.NewGuid():N}"),
                Tags = intent.Label is null ? null : new Dictionary<string, string> { ["label"] = intent.Label },
            };
            OrderRequestValidation.ValidateShape(request);
            var submit = await _submitOrder(request, cancellationToken).ConfigureAwait(false);
            if (submit.IsWarning)
            {
                errors.Add(submit.Message ?? submit.ErrorCode ?? "Order fill could not be confirmed.");
                continue;
            }

            if (!submit.Accepted || submit.FilledExecutionQuantity <= 0m)
            {
                errors.Add(submit.Message ?? submit.ErrorCode ?? "Order was not filled.");
                continue;
            }

            var filledSignalQty = MapFilledExecutionToSignalQuantity(
                submit.FilledExecutionQuantity,
                Math.Abs(signalDelta),
                _context.QuantityMultiplier);
            if (filledSignalQty == 0)
            {
                errors.Add("Broker reported zero filled quantity.");
                continue;
            }

            var signedFilledSignal = signalDelta > 0 ? filledSignalQty : -filledSignalQty;
            strategy.ApplySignalFill(signedFilledSignal, referencePrice);
            if (_context.VirtualPositionManagementEnabled)
            {
                _virtualPositions.ApplyFill(strategyEntryId, signedFilledSignal, referencePrice);
            }
        }

        return errors;
    }

    private string ResolveExecutionSymbol(DateOnly tradingDay)
    {
        if (_customContinuousResolver?.Invoke(_context.SignalInstrumentId, tradingDay) is { } custom)
        {
            return custom;
        }

        if (_context.ContinuousRolloverEnabled)
        {
            return _continuousResolver.ResolveContinuous(
                _symbolMapper.MapExecutionSymbol(_context.SignalInstrumentId),
                tradingDay).Value;
        }

        return _symbolMapper.MapExecutionSymbol(_context.SignalInstrumentId);
    }

    internal static int ComputeTargetSignalQuantity(StrategyOrderIntent intent, int currentSignalQty)
    {
        var qty = intent.Quantity > 0 ? intent.Quantity : 1;
        return intent.Kind switch
        {
            StrategyOrderActionKind.Buy => currentSignalQty < 0 ? qty : currentSignalQty + qty,
            StrategyOrderActionKind.SellShort => currentSignalQty > 0 ? -qty : currentSignalQty - qty,
            StrategyOrderActionKind.ExitLong => Math.Max(0, Math.Max(currentSignalQty, 0) - qty),
            StrategyOrderActionKind.ExitShort => Math.Min(0, Math.Min(currentSignalQty, 0) + qty),
            _ => currentSignalQty,
        };
    }

    internal static int MapFilledExecutionToSignalQuantity(
        decimal filledExecutionQty,
        int signalDeltaMagnitude,
        decimal quantityMultiplier)
    {
        if (filledExecutionQty <= 0m)
        {
            return 0;
        }

        var mult = quantityMultiplier <= 0m ? 1m : quantityMultiplier;
        var signal = (int)Math.Round(filledExecutionQty / mult, MidpointRounding.AwayFromZero);
        return Math.Min(signal, signalDeltaMagnitude);
    }
}