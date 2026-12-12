namespace QuantTrading.Domain;

/// <summary>
/// Domain financial primitives (see docs/DOMAIN_MODEL.md §2).
/// </summary>
public readonly record struct Price(decimal Value)
{
    public static Price Zero => new(0);
}

public readonly record struct Money(decimal Value)
{
    public static Money Zero => new(0);
}

public readonly record struct Quantity(decimal Value)
{
    public static Quantity Zero => new(0);
}