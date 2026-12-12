using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

/// <summary>Market data subscriptions routed by account binding (ADR-007).</summary>
public interface IAccountMarketDataClient
{
    Task SubscribeAsync(
        AccountId accountId,
        InstrumentId instrumentId,
        MarketDataType dataType,
        CancellationToken cancellationToken);

    Task UnsubscribeAsync(
        AccountId accountId,
        InstrumentId instrumentId,
        MarketDataType dataType,
        CancellationToken cancellationToken);
}