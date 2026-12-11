namespace QuantTrading.Domain;

public static class InstrumentPriceRules
{
    /// <summary>Returns true when <paramref name="price"/> aligns to <paramref name="tickSize"/>.</summary>
    public static bool IsOnTick(Price price, Price tickSize)
    {
        if (tickSize.Value <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tickSize), tickSize.Value, "Tick size must be positive.");
        }

        var remainder = price.Value % tickSize.Value;
        return remainder == 0;
    }

    public static Price RoundToTick(Price price, Price tickSize, MidpointRounding rounding = MidpointRounding.ToEven)
    {
        if (tickSize.Value <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tickSize), tickSize.Value, "Tick size must be positive.");
        }

        var ticks = decimal.Round(price.Value / tickSize.Value, 0, rounding);
        return new Price(ticks * tickSize.Value);
    }
}