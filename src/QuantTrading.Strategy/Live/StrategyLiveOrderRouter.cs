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
    private readonly Func<OrderRequest, CancellationToken, Task> _submitOrder;

    public StrategyLiveOrderRouter(
        StrategyOrderRouterContext context,
        TaifexContractRollover rollover,
        Func<OrderRequest, CancellationToken, Task> submitOrder)
    {
        _context = context;
        _continuousResolver = new ContinuousContractResolver(rollover, context.RolloverDaysBeforeSettlement);
        _symbolMapper = new OrderSymbolMapper(new OrderSymbolMapping(
            context.SignalInstrumentId,
            context.ExecutionInstrumentId ?? string.Empty,
            context.QuantityMultiplier));
        _virtualPositions = new VirtualPositionManager
        {
            Mode = string.Equals(context.ExecutionMode, "sync", StringComparison.OrdinalIgnoreCase)
                ? StrategyExecutionMode.Sync
                : StrategyExecutionMode.AA,
        };
        _submitOrder = submitOrder;
    }

    public VirtualPositionManager VirtualPositions => _virtualPositions;

    public async Task RouteIntentsAsync(
        string strategyEntryId,
        StrategyBase strategy,
        IReadOnlyList<StrategyOrderIntent> intents,
        decimal referencePrice,
        DateOnly tradingDay,
        CancellationToken cancellationToken)
    {
        foreach (var intent in intents)
        {
            var signedDelta = SignedDeltaForIntent(intent, strategy);
            if (signedDelta == 0)
            {
                continue;
            }

            if (_context.VirtualPositionManagementEnabled)
            {
                var desired = _virtualPositions.Get(strategyEntryId).NetQuantity + signedDelta;
                signedDelta = _virtualPositions.ComputeOrderDelta(strategyEntryId, desired);
            }

            if (signedDelta == 0)
            {
                strategy.ApplyVirtualFill(intent.Kind, intent.Quantity, referencePrice);
                continue;
            }

            var execSymbol = _context.ContinuousRolloverEnabled
                ? _continuousResolver.ResolveContinuous(
                    _symbolMapper.MapExecutionSymbol(_context.SignalInstrumentId),
                    tradingDay).Value
                : _symbolMapper.MapExecutionSymbol(_context.SignalInstrumentId);
            var qty = _symbolMapper.MapQuantity(Math.Abs(signedDelta));
            if (qty <= 0)
            {
                continue;
            }

            var side = signedDelta > 0 ? OrderSide.Buy : OrderSide.Sell;
            var request = new OrderRequest
            {
                InstrumentId = new InstrumentId(execSymbol),
                Side = side,
                OrderType = OrderType.Market,
                Quantity = new Quantity(qty),
                LimitPrice = null,
                TimeInForce = TimeInForce.ImmediateOrCancel,
                StrategyId = _context.StrategyId,
                AccountId = _context.AccountId,
                ClientOrderId = new ClientOrderId($"live-{strategyEntryId}-{Guid.NewGuid():N}"),
                Tags = intent.Label is null ? null : new Dictionary<string, string> { ["label"] = intent.Label },
            };
            OrderRequestValidation.ValidateShape(request);
            await _submitOrder(request, cancellationToken).ConfigureAwait(false);
            strategy.ApplyVirtualFill(intent.Kind, intent.Quantity, referencePrice);
            if (_context.VirtualPositionManagementEnabled)
            {
                _virtualPositions.ApplyFill(strategyEntryId, signedDelta > 0 ? qty : -qty, referencePrice);
            }
        }
    }

    private static int SignedDeltaForIntent(StrategyOrderIntent intent, StrategyBase strategy) =>
        intent.Kind switch
        {
            StrategyOrderActionKind.Buy => intent.Quantity,
            StrategyOrderActionKind.SellShort => -intent.Quantity,
            StrategyOrderActionKind.ExitLong => -Math.Min(intent.Quantity, Math.Max(strategy.CurrentContracts, 0)),
            StrategyOrderActionKind.ExitShort => Math.Min(intent.Quantity, Math.Max(-strategy.CurrentContracts, 0)),
            _ => 0,
        };
}