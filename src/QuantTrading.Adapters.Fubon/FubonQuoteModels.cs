namespace QuantTrading.Adapters.Fubon;

using QuantTrading.Domain;

public enum FubonQuoteAssetClass
{
    Future = 1,
    Option = 2,
    Stock = 3,
}

public sealed record FubonDirectoryEntry
{
    public required string InstrumentId { get; init; }

    public required FubonQuoteAssetClass AssetClass { get; init; }

    public required string BrokerSymbol { get; init; }

    public required string Name { get; init; }

    public string? Product { get; init; }

    public string? ContractMonth { get; init; }

    public decimal? StrikePrice { get; init; }

    public string? CallPut { get; init; }

    public string? Exchange { get; init; }

    public string? EndDate { get; init; }

    public bool Continuous { get; init; }
}

public sealed record FubonHistoryBar
{
    public required DateTimeOffset StartTaipei { get; init; }

    public required decimal Open { get; init; }

    public required decimal High { get; init; }

    public required decimal Low { get; init; }

    public required decimal Close { get; init; }

    public required decimal Volume { get; init; }
}

public sealed record FubonHistoryTick
{
    public required long TimeMicros { get; init; }

    public required decimal Price { get; init; }

    public required decimal Size { get; init; }

    public long? Serial { get; init; }

    public bool IsTrial { get; init; }
}

public sealed record FubonHistoryQuery
{
    public required FubonDirectoryEntry Instrument { get; init; }

    public required string Kind { get; init; }

    public required DateOnly FromTaipei { get; init; }

    public required DateOnly ToTaipei { get; init; }

    public required string Session { get; init; }
}

public sealed record FubonHistoryResult<T>
{
    public required IReadOnlyList<T> Rows { get; init; }

    public bool NotFound { get; init; }

    public int ApiCalls { get; init; }
}

public interface IFubonQuoteGateway : IAsyncDisposable
{
    bool IsConnected { get; }

    int HistoryApiCalls { get; }

    Task ConnectAsync(FubonNeoConnectionOptions options, CancellationToken cancellationToken);

    Task DisconnectAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<FubonDirectoryEntry>> ListDirectoryAsync(
        FubonQuoteAssetClass assetClass,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<FubonProductSpecEntry>> ListFutOptProductsAsync(
        FubonQuoteAssetClass assetClass,
        CancellationToken cancellationToken);

    Task<FubonSymbolTickerSnapshot?> TryGetTickerSnapshotAsync(
        string brokerSymbol,
        CancellationToken cancellationToken);

    Task<FubonHistoryResult<FubonHistoryBar>> GetHistoricalBarsAsync(
        FubonHistoryQuery query,
        CancellationToken cancellationToken);

    Task<FubonHistoryResult<FubonHistoryBar>> GetIntradayBarsAsync(
        FubonDirectoryEntry instrument,
        string session,
        CancellationToken cancellationToken);

    Task<FubonHistoryResult<FubonHistoryTick>> GetLatestSessionTicksAsync(
        FubonDirectoryEntry instrument,
        string session,
        CancellationToken cancellationToken);

    Task SubscribeTradesAsync(
        FubonDirectoryEntry instrument,
        string session,
        Action<TradeTick> onTrade,
        CancellationToken cancellationToken);
}
