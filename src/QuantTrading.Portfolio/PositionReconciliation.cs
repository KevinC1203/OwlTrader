namespace QuantTrading.Portfolio;

using QuantTrading.Domain;

public interface IBrokerPositionQuery
{
    Task<IReadOnlyList<BrokerPositionLine>> QueryPositionsAsync(
        AccountId accountId,
        CancellationToken cancellationToken);
}

public sealed record BrokerPositionLine(
    InstrumentId InstrumentId,
    decimal SignedLots,
    bool IsSpread,
    decimal? AveragePrice = null,
    decimal? UnrealizedProfit = null,
    decimal? MarketPrice = null,
    IReadOnlyList<BrokerSpreadLeg>? SpreadLegs = null,
    decimal? OrigLots = null,
    decimal? TradableLots = null,
    string? Currency = null,
    string? PositionKindDisplay = null,
    string? OrderTypeDisplay = null);

public sealed record BrokerSpreadLeg(InstrumentId InstrumentId, decimal SignedLots);

public sealed record SpreadLegReconciliationReport(
    InstrumentId SpreadKey,
    bool IsMatched,
    string Detail);

public static class PositionReconciliationService
{
    public sealed record OrderInFlightSnapshot(
        OrderId OrderId,
        InstrumentId InstrumentId,
        OrderStatus Status,
        decimal LocalFilledLots,
        decimal? BrokerFilledLots);

    public sealed record Result(
        bool IsAligned,
        bool HaltTrading,
        string? Reason,
        IReadOnlyList<SpreadLegReconciliationReport> SpreadReports);

    public static Result Evaluate(
        IReadOnlyDictionary<InstrumentId, decimal> localSignedLotsByInstrument,
        IReadOnlyList<BrokerPositionLine> brokerLines,
        IReadOnlyList<OrderInFlightSnapshot> inFlightOrders)
    {
        ArgumentNullException.ThrowIfNull(localSignedLotsByInstrument);
        ArgumentNullException.ThrowIfNull(brokerLines);
        ArgumentNullException.ThrowIfNull(inFlightOrders);

        var brokerNet = AggregateSignedLots(brokerLines);
        var spreadReports = new List<SpreadLegReconciliationReport>();
        foreach (var line in brokerLines)
        {
            if (line.IsSpread && line.SpreadLegs is { Count: > 0 } legs)
            {
                var detail = DescribeSpreadLegs(legs, localSignedLotsByInstrument, brokerNet);
                var matched = legs.All(leg =>
                    localSignedLotsByInstrument.TryGetValue(leg.InstrumentId, out var local)
                    && local == brokerNet.GetValueOrDefault(leg.InstrumentId));
                spreadReports.Add(new SpreadLegReconciliationReport(line.InstrumentId, matched, detail));
            }
        }
        var instruments = localSignedLotsByInstrument.Keys
            .Concat(brokerNet.Keys)
            .Distinct()
            .ToList();

        foreach (var instrumentId in instruments)
        {
            localSignedLotsByInstrument.TryGetValue(instrumentId, out var local);
            brokerNet.TryGetValue(instrumentId, out var broker);
            if (local == broker)
            {
                continue;
            }

            if (HasExplainingInFlight(instrumentId, inFlightOrders))
            {
                continue;
            }

            return new(
                false,
                true,
                $"Position mismatch for {instrumentId.Value}: local net {local} lots, broker net {broker} lots.",
                spreadReports);
        }

        return new(true, false, null, spreadReports);
    }

    private static string DescribeSpreadLegs(
        IReadOnlyList<BrokerSpreadLeg> legs,
        IReadOnlyDictionary<InstrumentId, decimal> localSignedLotsByInstrument,
        IReadOnlyDictionary<InstrumentId, decimal> brokerNetByInstrument)
    {
        var parts = legs.Select(leg =>
        {
            localSignedLotsByInstrument.TryGetValue(leg.InstrumentId, out var local);
            brokerNetByInstrument.TryGetValue(leg.InstrumentId, out var brokerNet);
            return $"{leg.InstrumentId.Value}: broker net {brokerNet}, spread leg {leg.SignedLots}, local {local}";
        });
        return string.Join("; ", parts);
    }

    private static Dictionary<InstrumentId, decimal> AggregateSignedLots(IReadOnlyList<BrokerPositionLine> lines)
    {
        var result = new Dictionary<InstrumentId, decimal>();
        foreach (var line in lines)
        {
            if (line.IsSpread && line.SpreadLegs is { Count: > 0 } legs)
            {
                foreach (var leg in legs)
                {
                    result[leg.InstrumentId] = result.GetValueOrDefault(leg.InstrumentId) + leg.SignedLots;
                }

                continue;
            }

            result[line.InstrumentId] = result.GetValueOrDefault(line.InstrumentId) + line.SignedLots;
        }

        return result;
    }

    private static bool HasExplainingInFlight(InstrumentId instrumentId, IReadOnlyList<OrderInFlightSnapshot> inFlight)
    {
        foreach (var snapshot in inFlight)
        {
            if (snapshot.InstrumentId != instrumentId)
            {
                continue;
            }

            if (snapshot.Status is OrderStatus.Unknown
                or OrderStatus.PendingSubmit
                or OrderStatus.PendingCancel)
            {
                return true;
            }

            if (snapshot.BrokerFilledLots is decimal brokerFilled
                && brokerFilled != snapshot.LocalFilledLots)
            {
                return true;
            }
        }

        return false;
    }
}