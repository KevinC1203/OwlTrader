namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;

public static class FubonNeoLotMath
{
    public static int EffectiveAfterLot(FutOptOrderResult row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var after = row.afterLot ?? 0;
        if (after > 0)
        {
            return after;
        }

        return (int)(row.lot ?? 0);
    }

    public static int RemainingLots(FutOptOrderResult row)
    {
        var effective = EffectiveAfterLot(row);
        var filled = row.filledLot ?? 0;
        return Math.Max(0, effective - filled);
    }
}