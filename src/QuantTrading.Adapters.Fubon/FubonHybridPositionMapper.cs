namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Abstractions;
using QuantTrading.Domain;
using QuantTrading.Portfolio;

internal static class FubonHybridPositionMapper
{
    public static IEnumerable<BrokerPositionLine> MapHybrid(
        HybridPosition row,
        IInstrumentSpecificationSource? specifications = null)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.isSpread || row.spreads is not { Count: > 0 } spreadLegs)
        {
            yield return MapSingle(row, specifications);
            yield break;
        }

        var legs = new List<BrokerSpreadLeg>();
        foreach (var leg in spreadLegs)
        {
            if (string.IsNullOrWhiteSpace(leg.symbol) || string.IsNullOrWhiteSpace(leg.expiryDate))
            {
                continue;
            }

            var instrument = FubonNeoInstrumentCodec.FromBrokerSymbol(leg.symbol, leg.expiryDate, specifications);
            var signed = leg.buySell == BsAction.Sell ? -(decimal)leg.tradableLot : (decimal)leg.tradableLot;
            legs.Add(new BrokerSpreadLeg(instrument, signed));
        }

        if (legs.Count == 0)
        {
            yield return MapSingle(row, specifications);
            yield break;
        }

        var spreadKey = new InstrumentId($"SPREAD:{row.symbol}-{row.expiryDate}");
        decimal? avg = row.price is double entry ? (decimal)entry : null;
        decimal? mark = decimal.TryParse(row.marketPrice, out var market) ? market : null;
        yield return new BrokerPositionLine(
            spreadKey,
            0,
            IsSpread: true,
            AveragePrice: avg,
            UnrealizedProfit: (decimal)row.profitOrLoss,
            MarketPrice: mark,
            SpreadLegs: legs,
            OrigLots: row.origLots,
            TradableLots: row.tradableLot,
            Currency: row.currency,
            OrderTypeDisplay: FubonBrokerDisplayMapper.FutOptOrderTypeLabel(row.orderType));
    }

    private static BrokerPositionLine MapSingle(HybridPosition row, IInstrumentSpecificationSource? specifications)
    {
        var lots = (decimal)row.tradableLot;
        var signed = row.buySell == BsAction.Sell ? -lots : lots;
        decimal? avg = row.price is double entry ? (decimal)entry : null;
        decimal? mark = decimal.TryParse(row.marketPrice, out var market) ? market : null;
        return new BrokerPositionLine(
            FubonNeoInstrumentCodec.FromBrokerSymbol(row.symbol, row.expiryDate, specifications),
            signed,
            IsSpread: false,
            AveragePrice: avg,
            UnrealizedProfit: (decimal)row.profitOrLoss,
            MarketPrice: mark,
            OrigLots: row.origLots,
            TradableLots: row.tradableLot,
            Currency: row.currency,
            PositionKindDisplay: row.positionKind.ToString(),
            OrderTypeDisplay: FubonBrokerDisplayMapper.FutOptOrderTypeLabel(row.orderType));
    }
}