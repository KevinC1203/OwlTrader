namespace QuantTrading.Live.MarketData;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

/// <summary>CI-friendly stand-in for live WebSocket: posts a single trade through ingress.</summary>
public sealed class FakeLiveWebSocketMarketDataDriver : IMarketDataDriver
{
    private readonly TradeTick _trade;

    public FakeLiveWebSocketMarketDataDriver(TradeTick trade) => _trade = trade;

    public async Task RunAsync(ITradingKernel kernel, CancellationToken cancellationToken)
    {
        kernel.DataEngine.Subscribe(_trade.InstrumentId, MarketDataType.Trade);
        kernel.DataEngine.Subscribe(_trade.InstrumentId, MarketDataType.Bar);
        kernel.Post(new TradeMarketDataEvent
        {
            Envelope = new EventEnvelope
            {
                EventId = EventId.New(),
                EventTimestampNs = _trade.EventTimestamp.Value,
                ReceiveTimestampNs = kernel.Clock.UtcNowNs,
                Source = "FakeLiveWebSocket",
            },
            Kind = MarketDataEventKind.TradeReceived,
            Trade = _trade,
        });

        await kernel.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
}