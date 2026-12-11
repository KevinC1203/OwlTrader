namespace QuantTrading.Risk;

public sealed record RiskLimits
{
    public required decimal MaxNetPosition { get; init; }

    public required decimal MaxOrderQuantity { get; init; }
}