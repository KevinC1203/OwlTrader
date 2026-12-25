namespace QuantTrading.TradingCalendar;

public static class TaifexTickEncoding
{
    public static (int Denominator, int MinMovement) FromDecimalTick(decimal tick)
    {
        if (tick <= 0)
        {
            return (1, 1);
        }

        if (tick == 0.05m)
        {
            return (100, 5);
        }

        if (tick == 0.25m)
        {
            return (100, 25);
        }

        if (tick == 0.2m)
        {
            return (10, 2);
        }

        if (tick < 1m)
        {
            var denominator = (int)Math.Round(1m / tick, MidpointRounding.AwayFromZero);
            if (denominator <= 0)
            {
                denominator = 1;
            }

            return (denominator, 1);
        }

        return (1, (int)Math.Round(tick, MidpointRounding.AwayFromZero));
    }
}