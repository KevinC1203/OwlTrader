namespace QuantTrading.Domain;

/// <summary>
/// QuoteManager Symbol Dictionary defaults keyed by <see cref="SymbolRoot"/>.
/// </summary>
public sealed record SymbolDictionaryEntry
{
    public required string SymbolRoot { get; init; }

    public SymbolAssetClass AssetClass { get; init; } = SymbolAssetClass.Futures;

    public string Exchange { get; init; } = "TAIFEX";

    public string Currency { get; init; } = "TWD";

    public int PriceScaleDenominator { get; init; } = 1;

    public int MinMovement { get; init; } = 1;

    public decimal BigPointValue { get; init; }

    public string SessionTimeZone { get; init; } = "Asia/Taipei";

    public IReadOnlyList<TradingSessionRule> Sessions { get; init; } = [];

    public string? DisplayName { get; init; }

    public string? ContractCodePrefix { get; init; }

    /// <summary>Month letter convention for this root (default <see cref="FuturesMonthCodeScheme.Auto"/>).</summary>
    public FuturesMonthCodeScheme MonthCodeScheme { get; init; } = FuturesMonthCodeScheme.Auto;

    /// <summary>Year token convention for this root (default <see cref="FuturesYearFormat.Auto"/>).</summary>
    public FuturesYearFormat YearFormat { get; init; } = FuturesYearFormat.Auto;
}