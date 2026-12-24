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
    decimal? MarketPrice = null);

public static class PositionReconciliationService
{
    public sealed record OrderInFlightSnapshot(
        OrderId OrderId,
        InstrumentId InstrumentId,
        OrderStatus Status,
        decimal LocalFilledLots,
        decimal? BrokerFilledLots);

    public sealed record Result(bool IsAligned, bool HaltTrading, string? Reason);

    public static Result Evaluate(
        IReadOnlyDictionary<InstrumentId, decimal> localSignedLotsByInstrument,
        IReadOnlyList<BrokerPositionLine> brokerLines,
        IReadOnlyList<OrderInFlightSnapshot> inFlightOrders)
    {
        ArgumentNullException.ThrowIfNull(localSignedLotsByInstrument);
        ArgumentNullException.ThrowIfNull(brokerLines);
        ArgumentNullException.ThrowIfNull(inFlightOrders);

        foreach (var line in brokerLines)
        {
            if (line.IsSpread)
            {
                return new(false, true, "Broker spread position is not supported in MVP.");
            }
        }

        var brokerNet = AggregateSignedLots(brokerLines);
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
                $"Position mismatch for {instrumentId.Value}: local net {local} lots, broker net {broker} lots.");
        }

        return new(true, false, null);
    }

    private static Dictionary<InstrumentId, decimal> AggregateSignedLots(IReadOnlyList<BrokerPositionLine> lines)
    {
        var result = new Dictionary<InstrumentId, decimal>();
        foreach (var line in lines)
        {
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