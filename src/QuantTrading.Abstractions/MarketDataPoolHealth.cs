namespace QuantTrading.Abstractions;

/// <summary>Broker-neutral health snapshot for a single market-data WebSocket shard.</summary>
public sealed record MarketDataShardHealthSnapshot(
    int ShardIndex,
    string State,
    int SubscriptionCount,
    int MaxSubscriptions,
    DateTimeOffset? LastMessageUtc,
    int ReconnectCount);

/// <summary>Broker-neutral health snapshot for a market-data WebSocket shard pool.</summary>
public sealed record MarketDataPoolHealthSnapshot(
    int ActiveShards,
    int MaxShards,
    int TotalSubscriptions,
    int CapacitySubscriptions,
    IReadOnlyList<MarketDataShardHealthSnapshot> Shards);

/// <summary>Implemented by sharded market-data clients to report live pool health without leaking broker SDK types.</summary>
public interface IMarketDataPoolHealthProvider
{
    MarketDataPoolHealthSnapshot GetMarketDataPoolHealth();
}
