namespace QuantTrading.Domain;

/// <summary>REQ-009 cross-module trading invariants.</summary>
public static class TradingInvariants
{
    public static void AssertInvOrd1AndOrd2(Order order) => OrderQuantityInvariant.Validate(order);

    public static void AssertInvPos1MatchesFills(
        decimal signedPosition,
        IEnumerable<Fill> fills,
        decimal contractMultiplier)
    {
        var buy = 0m;
        var sell = 0m;
        foreach (var fill in fills)
        {
            if (fill.Side == OrderSide.Buy)
            {
                buy += fill.Quantity.Value;
            }
            else
            {
                sell += fill.Quantity.Value;
            }
        }

        var expected = (buy - sell);
        if (signedPosition != expected)
        {
            throw new InvalidOperationException(
                $"INV-POS-1 violated: signed position {signedPosition} != fill net {expected}.");
        }

        _ = contractMultiplier;
    }

    public static void AssertInvMd1(Bar bar)
    {
        if (bar.Volume.Value < 0)
        {
            throw new InvalidOperationException("INV-MD-1: bar volume cannot be negative.");
        }

        var high = bar.High.Value;
        var low = bar.Low.Value;
        var open = bar.Open.Value;
        var close = bar.Close.Value;
        var max = Math.Max(Math.Max(open, close), high);
        var min = Math.Min(Math.Min(open, close), low);
        if (high < max || low > min)
        {
            throw new InvalidOperationException("INV-MD-1: bar OHLC range inconsistent.");
        }
    }
}