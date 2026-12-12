namespace QuantTrading.Portfolio.Tests;

using QuantTrading.Domain;

public sealed class PositionReconciliationTests
{
    private static readonly InstrumentId Tx = new("TX-202612");

    [Fact]
    public void REQ003_AC05_Broker_mismatch_halts_without_overwriting_local()
    {
        var local = new Dictionary<InstrumentId, decimal> { [Tx] = 1 };
        var broker = new List<BrokerPositionLine> { new(Tx, 2, false) };

        var result = PositionReconciliationService.Evaluate(local, broker, []);

        Assert.False(result.IsAligned);
        Assert.True(result.HaltTrading);
        Assert.Contains("mismatch", result.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void REQ003_reconcile_allows_mismatch_when_unknown_order_in_flight()
    {
        var local = new Dictionary<InstrumentId, decimal> { [Tx] = 1 };
        var broker = new List<BrokerPositionLine> { new(Tx, 2, false) };
        var inFlight = new[]
        {
            new PositionReconciliationService.OrderInFlightSnapshot(
                new OrderId("o1"),
                Tx,
                OrderStatus.Unknown,
                0,
                null),
        };

        var result = PositionReconciliationService.Evaluate(local, broker, inFlight);

        Assert.True(result.IsAligned);
        Assert.False(result.HaltTrading);
    }
}