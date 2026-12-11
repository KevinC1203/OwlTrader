namespace QuantTrading.Portfolio;

using QuantTrading.Cache;
using QuantTrading.Domain;

public sealed class PortfolioEngine
{
    private readonly TradingCache _cache;
    private readonly decimal _contractMultiplier;
    private readonly Dictionary<(AccountId, InstrumentId), FifoLedger> _ledgers = new();

    public PortfolioEngine(TradingCache cache, decimal contractMultiplier)
    {
        _cache = cache;
        _contractMultiplier = contractMultiplier;
    }

    public void ApplyFill(AccountId accountId, Fill fill)
    {
        ArgumentNullException.ThrowIfNull(fill);

        var ledger = GetLedger(accountId, fill.InstrumentId);
        var realizedDelta = ledger.Apply(fill.Side, fill.Quantity.Value, fill.Price.Value, _contractMultiplier);
        PersistPosition(accountId, fill.InstrumentId, ledger, realizedDelta, fill);
    }

    public void MarkUnrealized(AccountId accountId, InstrumentId instrumentId, Price markPrice)
    {
        var position = _cache.GetPosition(accountId, instrumentId);
        var ledger = GetLedger(accountId, instrumentId);
        if (position is null)
        {
            return;
        }

        var unrealized = ledger.CalculateUnrealized(markPrice.Value, _contractMultiplier);
        _cache.UpsertPosition(position with { UnrealizedPnL = new Money(unrealized) });
    }

    private FifoLedger GetLedger(AccountId accountId, InstrumentId instrumentId)
    {
        var key = (accountId, instrumentId);
        if (!_ledgers.TryGetValue(key, out var ledger))
        {
            ledger = new FifoLedger();
            _ledgers[key] = ledger;
        }

        return ledger;
    }

    private void PersistPosition(
        AccountId accountId,
        InstrumentId instrumentId,
        FifoLedger ledger,
        decimal realizedDelta,
        Fill fill)
    {
        var existing = _cache.GetPosition(accountId, instrumentId);
        var realized = (existing?.RealizedPnL.Value ?? 0) + realizedDelta;
        var fees = (existing?.Fees.Value ?? 0) + fill.Commission.Value;
        var signed = ledger.SignedQuantity;
        var side = signed switch
        {
            > 0 => PositionSide.Long,
            < 0 => PositionSide.Short,
            _ => PositionSide.Net,
        };

        var position = new Position
        {
            PositionId = existing?.PositionId ?? new PositionId($"{accountId.Value}-{instrumentId.Value}"),
            AccountId = accountId,
            InstrumentId = instrumentId,
            Side = side,
            Quantity = new Quantity(Math.Abs(signed)),
            AverageEntryPrice = new Price(ledger.AverageEntryPrice),
            RealizedPnL = new Money(realized),
            UnrealizedPnL = existing?.UnrealizedPnL ?? Money.Zero,
            Fees = new Money(fees),
            LastUpdatedTimestamp = fill.EventTimestamp,
        };
        _cache.UpsertPosition(position);
    }

    private sealed class FifoLedger
    {
        private readonly Queue<Lot> _longLots = new();
        private readonly Queue<Lot> _shortLots = new();

        public decimal SignedQuantity =>
            _longLots.Sum(l => l.Quantity) - _shortLots.Sum(l => l.Quantity);

        public decimal AverageEntryPrice
        {
            get
            {
                var signed = SignedQuantity;
                if (signed == 0)
                {
                    return 0;
                }

                if (signed > 0)
                {
                    return _longLots.Sum(l => l.Quantity * l.Price) / signed;
                }

                var shortQty = _shortLots.Sum(l => l.Quantity);
                return _shortLots.Sum(l => l.Quantity * l.Price) / shortQty;
            }
        }

        public decimal Apply(OrderSide side, decimal quantity, decimal price, decimal multiplier)
        {
            return side == OrderSide.Buy
                ? ApplyBuy(quantity, price, multiplier)
                : ApplySell(quantity, price, multiplier);
        }

        public decimal CalculateUnrealized(decimal markPrice, decimal multiplier)
        {
            var signed = SignedQuantity;
            if (signed == 0)
            {
                return 0;
            }

            return (markPrice - AverageEntryPrice) * signed * multiplier;
        }

        private decimal ApplyBuy(decimal quantity, decimal price, decimal multiplier)
        {
            var realized = 0m;
            var remaining = quantity;
            while (remaining > 0 && _shortLots.Count > 0)
            {
                var lot = _shortLots.Peek();
                var closeQty = Math.Min(remaining, lot.Quantity);
                realized += (lot.Price - price) * closeQty * multiplier;
                lot.Quantity -= closeQty;
                remaining -= closeQty;
                if (lot.Quantity == 0)
                {
                    _shortLots.Dequeue();
                }
            }

            if (remaining > 0)
            {
                _longLots.Enqueue(new Lot { Quantity = remaining, Price = price });
            }

            return realized;
        }

        private decimal ApplySell(decimal quantity, decimal price, decimal multiplier)
        {
            var realized = 0m;
            var remaining = quantity;
            while (remaining > 0 && _longLots.Count > 0)
            {
                var lot = _longLots.Peek();
                var closeQty = Math.Min(remaining, lot.Quantity);
                realized += (price - lot.Price) * closeQty * multiplier;
                lot.Quantity -= closeQty;
                remaining -= closeQty;
                if (lot.Quantity == 0)
                {
                    _longLots.Dequeue();
                }
            }

            if (remaining > 0)
            {
                _shortLots.Enqueue(new Lot { Quantity = remaining, Price = price });
            }

            return realized;
        }

        private sealed class Lot
        {
            public required decimal Quantity { get; set; }

            public required decimal Price { get; init; }
        }
    }
}