namespace QuantTrading.Risk;

public sealed record RiskLimits
{
    public required decimal MaxNetPosition { get; init; }

    public required decimal MaxOrderQuantity { get; init; }

    public int StaleQuoteSecondsDay { get; init; } = 30;

    public int StaleQuoteSecondsNight { get; init; } = 60;

    public decimal OrderRatePerSecond { get; init; } = 50;

    public decimal MarginUtilizationMaxPct { get; init; } = 80;

    public decimal MaxDailyLossTwd { get; init; }

    public int LimitPriceDeviationTicks { get; init; }

    public bool KillSwitchAutoFlatten { get; init; }
}