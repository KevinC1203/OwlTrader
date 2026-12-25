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

        var now = clock();
        foreach (var line in brokerLines)
        {
            if (line.IsSpread && line.SpreadLegs is { Count: > 0 } legs)
            {
                foreach (var leg in legs)
                {
                    if (leg.SignedLots == 0)
                    {
                        continue;
                    }

                    ImportLeg(cache, portfolio, accountId, leg.InstrumentId, leg.SignedLots, line, now);
                }

                continue;
            }

            if (line.SignedLots == 0)
            {
                continue;
            }

            ImportLeg(cache, portfolio, accountId, line.InstrumentId, line.SignedLots, line, now);
        }

        return true;
    }

    private static void ImportLeg(
        TradingCache cache,
        PortfolioEngine portfolio,
        AccountId accountId,
        InstrumentId instrumentId,
        decimal signedLots,
        BrokerPositionLine line,
        UtcNanoseconds now)
    {
        var side = signedLots > 0 ? OrderSide.Buy : OrderSide.Sell;
        var qty = new Quantity(Math.Abs(signedLots));
        var entryPrice = line.AveragePrice is > 0 ? line.AveragePrice.Value : 0m;
        var fill = new Fill
        {
            FillId = new FillId($"broker-import:{accountId.Value}:{instrumentId.Value}"),
            OrderId = new OrderId($"broker-import:{instrumentId.Value}"),
            InstrumentId = instrumentId,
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
            portfolio.MarkUnrealized(accountId, instrumentId, new Price(mark));
            if (cache.GetPosition(accountId, instrumentId) is { } pos)
            {
                cache.UpsertPosition(pos with { UnrealizedPnL = new Money(unrealized) });
            }
        }
    }
}