namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;

public static class FubonNeoLotMath
{
    public static int EffectiveAfterLot(FutOptOrderResult row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return EffectiveAfterLot(row.lot, row.afterLot);
    }

    public static int EffectiveAfterLot(long? lot, int? afterLot)
    {
        var after = afterLot ?? 0;
        if (after > 0)
        {
            return after;
        }

        return (int)(lot ?? 0);
    }

    public static int RemainingLots(FutOptOrderResult row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return RemainingLots(row.lot, row.afterLot, row.filledLot);
    }

    public static int RemainingLots(long? lot, int? afterLot, int? filledLot)
    {
        var effective = EffectiveAfterLot(lot, afterLot);
        var filled = filledLot ?? 0;
        return Math.Max(0, effective - filled);
    }
}