namespace QuantTrading.Portfolio.Tests;

using QuantTrading.Domain;

public sealed class PositionReconciliationSpreadTests
{
    private static readonly InstrumentId Near = new("TX-202612");
    private static readonly InstrumentId Far = new("TX-202703");
    private static readonly InstrumentId SpreadKey = new("SPREAD:TX-TX");

    [Fact]
    public void REQ003_spread_legs_matched_when_local_matches_broker()
    {
        var local = new Dictionary<InstrumentId, decimal>
        {
            [Near] = 1,
            [Far] = -1,
        };
        var broker = new List<BrokerPositionLine>
        {
            new(
                SpreadKey,
                0,
                IsSpread: true,
                SpreadLegs:
                [
                    new BrokerSpreadLeg(Near, 1),
                    new BrokerSpreadLeg(Far, -1),
                ]),
        };

        var result = PositionReconciliationService.Evaluate(local, broker, []);
        Assert.True(result.IsAligned);
        Assert.False(result.HaltTrading);
        Assert.Single(result.SpreadReports);
        Assert.True(result.SpreadReports[0].IsMatched);
    }

    [Fact]
    public void REQ003_spread_leg_mismatch_halts_with_detail()
    {
        var local = new Dictionary<InstrumentId, decimal> { [Near] = 1 };
        var broker = new List<BrokerPositionLine>
        {
            new(
                SpreadKey,
                0,
                IsSpread: true,
                SpreadLegs:
                [
                    new BrokerSpreadLeg(Near, 1),
                    new BrokerSpreadLeg(Far, -1),
                ]),
        };

        var result = PositionReconciliationService.Evaluate(local, broker, []);
        Assert.False(result.IsAligned);
        Assert.True(result.HaltTrading);
        Assert.Contains("Spread leg mismatch", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void REQ003_single_leg_future_still_reconciles()
    {
        var local = new Dictionary<InstrumentId, decimal> { [Near] = 2 };
        var broker = new List<BrokerPositionLine> { new(Near, 2, false) };

        var result = PositionReconciliationService.Evaluate(local, broker, []);
        Assert.True(result.IsAligned);
    }
}