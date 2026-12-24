namespace QuantTrading.Core.Reconciliation;

using QuantTrading.Cache;
using QuantTrading.Domain;
using QuantTrading.Portfolio;

/// <summary>Imports broker net positions into the local cache when the session starts flat.</summary>
public static class BrokerPositionImporter
{
    public static bool TryImportIfLocalFlat(
        TradingCache cache,
        PortfolioEngine portfolio,
        AccountId accountId,
        IReadOnlyList<BrokerPositionLine> brokerLines,
        Func<UtcNanoseconds> clock)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(portfolio);
        ArgumentNullException.ThrowIfNull(brokerLines);
        ArgumentNullException.ThrowIfNull(clock);

        if (cache.GetPositions(accountId).Count > 0)
        {
            return false;
        }

        if (brokerLines.Count == 0)
        {
            return true;
        }

        if (brokerLines.Any(l => l.IsSpread))
        {
            return false;
        }

        var now = clock();
        foreach (var line in brokerLines)
        {
            if (line.SignedLots == 0)
            {
                continue;
            }

            var side = line.SignedLots > 0 ? OrderSide.Buy : OrderSide.Sell;
            var qty = new Quantity(Math.Abs(line.SignedLots));
            var entryPrice = line.AveragePrice is > 0 ? line.AveragePrice.Value : 0m;
            var fill = new Fill
            {
                FillId = new FillId($"broker-import:{accountId.Value}:{line.InstrumentId.Value}"),
                OrderId = new OrderId($"broker-import:{line.InstrumentId.Value}"),
                InstrumentId = line.InstrumentId,
                Side = side,
                Quantity = qty,
                Price = new Price(entryPrice),
                Commission = Money.Zero,
                Currency = "TWD",
                EventTimestamp = now,
                ReceiveTimestamp = now,
            };
            portfolio.ApplyFill(accountId, fill);
            cache.RecordFill(accountId, fill);
            if (line.UnrealizedProfit is decimal unrealized
                && line.MarketPrice is decimal mark
                && mark > 0)
            {
                portfolio.MarkUnrealized(accountId, line.InstrumentId, new Price(mark));
                if (cache.GetPosition(accountId, line.InstrumentId) is { } pos)
                {
                    cache.UpsertPosition(pos with { UnrealizedPnL = new Money(unrealized) });
                }
            }
        }

        return true;
    }
}