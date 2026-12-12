namespace QuantTrading.Live.MarketData;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

/// <summary>Steps trade ticks through core ingress (same ordering as backtest).</summary>
public sealed class ReplayTradeMarketDataDriver : IMarketDataDriver
{
    private readonly IReadOnlyList<TradeTick> _trades;

    public ReplayTradeMarketDataDriver(IReadOnlyList<TradeTick> trades) => _trades = trades;

    public async Task RunAsync(ITradingKernel kernel, CancellationToken cancellationToken)
    {
        foreach (var instrument in _trades.Select(t => t.InstrumentId).Distinct())
        {
            kernel.DataEngine.Subscribe(instrument, MarketDataType.Trade);
            kernel.DataEngine.Subscribe(instrument, MarketDataType.Bar);
        }

        for (var i = 0; i < _trades.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var trade = _trades[i];
            if (kernel.Clock is QuantTrading.Core.Clock.BacktestClock backtestClock)
            {
                kernel.Post(new AdvanceCoreTimeCommand { UtcNanoseconds = trade.EventTimestamp.Value });
            }

            kernel.Post(new TradeMarketDataEvent
            {
                Envelope = new EventEnvelope
                {
                    EventId = EventId.New(),
                    EventTimestampNs = trade.EventTimestamp.Value,
                    ReceiveTimestampNs = trade.ReceiveTimestamp.Value,
                    Source = "ReplayTradeDriver",
                },
                Kind = MarketDataEventKind.TradeReceived,
                Trade = trade,
            });
            await kernel.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}