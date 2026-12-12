using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

public interface IDataClient
{
    Task ConnectAsync(CancellationToken cancellationToken);

    Task DisconnectAsync(CancellationToken cancellationToken);

    Task SubscribeAsync(
        InstrumentId instrumentId,
        MarketDataType dataType,
        CancellationToken cancellationToken);

    Task UnsubscribeAsync(
        InstrumentId instrumentId,
        MarketDataType dataType,
        CancellationToken cancellationToken);
}