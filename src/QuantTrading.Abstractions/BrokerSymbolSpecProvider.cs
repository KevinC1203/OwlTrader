namespace QuantTrading.Abstractions;

public sealed record BrokerSymbolCatalogStatus(
    bool Supported,
    bool Connected,
    string? Source);

public sealed record BrokerSymbolSearchHit(
    string Symbol,
    string? DisplayName,
    string Exchange,
    string AssetClass,
    string? ResolvedSymbol = null,
    string Source = "broker");

public sealed class BrokerSymbolSpecPatch
{
    public string? DisplayName { get; init; }

    public string? Description { get; init; }

    public string? AssetClass { get; init; }

    public string? Exchange { get; init; }

    public int? PriceScaleDenominator { get; init; }

    public int? MinMovement { get; init; }

    public decimal? BigPointValue { get; init; }

    public string? Currency { get; init; }

    public string? SettlementOrExpiry { get; init; }
}

public sealed record BrokerSymbolSpecResult(
    bool Supported,
    bool Found,
    string Source,
    string RequestedSymbol,
    string? ResolvedSymbol,
    BrokerSymbolSpecPatch? Spec);

public interface IBrokerSymbolSpecProvider
{
    ValueTask<BrokerSymbolCatalogStatus> GetStatusAsync(CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<BrokerSymbolSearchHit>> SearchAsync(
        string query,
        CancellationToken cancellationToken = default);

    ValueTask<BrokerSymbolSpecResult> GetSpecAsync(
        string symbol,
        string? exchange,
        CancellationToken cancellationToken = default);
}