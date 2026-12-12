namespace QuantTrading.Adapters.Example;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class ExampleMarketDataClient : IDataClient
{
    private readonly Action<MarketDataEvent> _postMarket;

    public ExampleMarketDataClient(Action<MarketDataEvent> postMarket) =>
        _postMarket = postMarket;

    public Task ConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task DisconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task SubscribeAsync(InstrumentId instrumentId, MarketDataType dataType, CancellationToken cancellationToken)
    {
        if (dataType != MarketDataType.Trade)
        {
            return Task.CompletedTask;
        }

        _postMarket(new TradeMarketDataEvent
        {
            Envelope = new EventEnvelope
            {
                EventId = EventId.New(),
                EventTimestampNs = 1,
                ReceiveTimestampNs = 2,
                Source = ExampleCapabilities.ClientId,
            },
            Kind = MarketDataEventKind.TradeReceived,
            Trade = new TradeTick
            {
                InstrumentId = instrumentId,
                Price = new Price(20000),
                Quantity = new Quantity(1),
                EventTimestamp = new UtcNanoseconds(1),
                ReceiveTimestamp = new UtcNanoseconds(2),
            },
        });
        return Task.CompletedTask;
    }

    public Task UnsubscribeAsync(InstrumentId instrumentId, MarketDataType dataType, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}