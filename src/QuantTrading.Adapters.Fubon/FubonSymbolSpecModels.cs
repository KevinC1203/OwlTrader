namespace QuantTrading.Adapters.Fubon;

public sealed record FubonProductSpecEntry
{
    public required string Product { get; init; }

    public required string Name { get; init; }

    public string? Exchange { get; init; }

    public decimal? ContractSize { get; init; }

    public decimal? TickNum { get; init; }

    public string? Currency { get; init; }

    public string? UnderlyingSymbol { get; init; }

    public FubonQuoteAssetClass AssetClass { get; init; }
}

public sealed record FubonSymbolTickerSnapshot
{
    public required string Symbol { get; init; }

    public string? ResolvedSymbol { get; init; }

    public string? Name { get; init; }

    public string? Product { get; init; }

    public string? ContractMonth { get; init; }

    public string? Exchange { get; init; }

    public string? EndDate { get; init; }

    public decimal? TickNum { get; init; }

    public decimal? ContractSize { get; init; }

    public string? Currency { get; init; }

    public FubonQuoteAssetClass AssetClass { get; init; }
}