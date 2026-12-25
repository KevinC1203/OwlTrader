namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Domain;
using QuantTrading.Portfolio;

internal static class FubonHybridPositionMapper
{
    public static IEnumerable<BrokerPositionLine> MapHybrid(HybridPosition row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.isSpread || row.spreads is not { Count: > 0 } spreadLegs)
        {
            yield return MapSingle(row);
            yield break;
        }

        var legs = new List<BrokerSpreadLeg>();
        foreach (var leg in spreadLegs)
        {
            if (string.IsNullOrWhiteSpace(leg.symbol) || string.IsNullOrWhiteSpace(leg.expiryDate))
            {
                continue;
            }

            var instrument = FubonNeoInstrumentCodec.FromBrokerSymbol(leg.symbol, leg.expiryDate);
            var signed = leg.buySell == BsAction.Sell ? -(decimal)leg.tradableLot : (decimal)leg.tradableLot;
            legs.Add(new BrokerSpreadLeg(instrument, signed));
        }

        if (legs.Count == 0)
        {
            yield return MapSingle(row);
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
            SpreadLegs: legs);
    }

    private static BrokerPositionLine MapSingle(HybridPosition row)
    {
        var lots = (decimal)row.tradableLot;
        var signed = row.buySell == BsAction.Sell ? -lots : lots;
        decimal? avg = row.price is double entry ? (decimal)entry : null;
        decimal? mark = decimal.TryParse(row.marketPrice, out var market) ? market : null;
        return new BrokerPositionLine(
            FubonNeoInstrumentCodec.FromBrokerSymbol(row.symbol, row.expiryDate),
            signed,
            IsSpread: false,
            AveragePrice: avg,
            UnrealizedProfit: (decimal)row.profitOrLoss,
            MarketPrice: mark);
    }
}