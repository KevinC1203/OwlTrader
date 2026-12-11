namespace QuantTrading.Domain;

/// <summary>
/// Domain financial primitives (see docs/DOMAIN_MODEL.md §2).
/// </summary>
public readonly record struct Price(decimal Value);

public readonly record struct Money(decimal Value);

public readonly record struct Quantity(decimal Value);