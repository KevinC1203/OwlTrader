namespace QuantTrading.Domain;

/// <summary>Maps a continuous synthetic instrument to an outright expiry contract.</summary>
public sealed record ContinuousContractMapping
{
    public required ContinuousInstrumentId ContinuousInstrumentId { get; init; }

    public required InstrumentId ActiveOutrightInstrumentId { get; init; }

    public required RolloverPolicy RolloverPolicy { get; init; }

    public required UtcNanoseconds EffectiveFromNs { get; init; }

    public string? MappingVersion { get; init; }
}

public sealed record RolloverPolicy
{
    public required RolloverPolicyKind Kind { get; init; }

    /// <summary>Trading days before expiry when roll occurs (MVP Taiwan futures).</summary>
    public required int TradingDaysBeforeExpiry { get; init; }

    public bool ApplyPriceBackAdjustment { get; init; }
}