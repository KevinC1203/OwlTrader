namespace QuantTrading.Risk;

using QuantTrading.Abstractions;
using QuantTrading.Cache;
using QuantTrading.Domain;

public sealed class KillSwitchFlattenService
{
    public const string FlattenOrderTag = "kill-switch-flatten";

    private readonly TradingCache _cache;
    private readonly Func<SubmitOrderCommand, bool> _postSubmit;
    private readonly Func<CancelOrderCommand, bool> _postCancel;
    private readonly Func<UtcNanoseconds> _clock;
    private readonly IReadOnlySet<AccountId>? _accounts;

    public KillSwitchFlattenService(
        TradingCache cache,
        Func<SubmitOrderCommand, bool> postSubmit,
        Func<CancelOrderCommand, bool> postCancel,
        Func<UtcNanoseconds> clock,
        IReadOnlySet<AccountId>? accounts = null)
    {
        _cache = cache;
        _postSubmit = postSubmit;
        _postCancel = postCancel;
        _clock = clock;
        _accounts = accounts;
    }

    public KillSwitchFlattenResult FlattenAll(string reason)
    {
        var canceled = 0;
        foreach (var order in _cache.GetOpenOrders())
        {
            if (order.AccountId is not AccountId orderAccount
                || (_accounts is not null && !_accounts.Contains(orderAccount)))
            {
                continue;
            }

            if (_postCancel(new CancelOrderCommand
            {
                OrderId = order.OrderId,
                CorrelationId = Guid.NewGuid(),
                CommandTimestampNs = _clock().Value,
            }))
            {
                canceled++;
            }
        }

        var flattened = new List<KillSwitchFlattenLine>();
        foreach (var position in _cache.GetAllPositions())
        {
            if (_accounts is not null && !_accounts.Contains(position.AccountId))
            {
                continue;
            }

            var signed = position.Side switch
            {
                PositionSide.Long => position.Quantity.Value,
                PositionSide.Short => -position.Quantity.Value,
                _ => 0m,
            };
            if (signed == 0)
            {
                continue;
            }

            var side = signed > 0 ? OrderSide.Sell : OrderSide.Buy;
            var request = new OrderRequest
            {
                InstrumentId = position.InstrumentId,
                Side = side,
                OrderType = OrderType.Market,
                Quantity = new Quantity(Math.Abs(signed)),
                TimeInForce = TimeInForce.ImmediateOrCancel,
                AccountId = position.AccountId,
                StrategyId = new StrategyId("kill-switch"),
                ClientOrderId = new ClientOrderId($"kill-flatten-{Guid.NewGuid():N}"),
                Tags = new Dictionary<string, string>
                {
                    [FlattenOrderTag] = "true",
                    ["reason"] = reason,
                },
            };
            OrderRequestValidation.ValidateShape(request);
            var posted = _postSubmit(new SubmitOrderCommand
            {
                Request = request,
                CorrelationId = Guid.NewGuid(),
                CommandTimestampNs = _clock().Value,
            });
            flattened.Add(new KillSwitchFlattenLine(position.AccountId, position.InstrumentId, signed, posted));
        }

        return new KillSwitchFlattenResult(canceled, flattened);
    }
}

public sealed record KillSwitchFlattenLine(
    AccountId AccountId,
    InstrumentId InstrumentId,
    decimal SignedQuantity,
    bool Submitted);

public sealed record KillSwitchFlattenResult(
    int CanceledOpenOrders,
    IReadOnlyList<KillSwitchFlattenLine> FlattenOrders);