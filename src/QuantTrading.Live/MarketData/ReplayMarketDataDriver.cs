namespace QuantTrading.Live.MarketData;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

/// <summary>Steps catalog/historical bars through core ingress (same ordering as backtest).</summary>
public sealed class ReplayMarketDataDriver : IMarketDataDriver
{
    private readonly IReadOnlyList<Bar> _bars;

    public ReplayMarketDataDriver(IReadOnlyList<Bar> bars) => _bars = bars;

    public async Task RunAsync(ITradingKernel kernel, CancellationToken cancellationToken)
    {
        foreach (var instrument in _bars.Select(b => b.InstrumentId).Distinct())
        {
            kernel.DataEngine.Subscribe(instrument, MarketDataType.Bar);
        }

        for (var i = 0; i < _bars.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bar = _bars[i];
            if (kernel.Clock is QuantTrading.Core.Clock.BacktestClock backtestClock)
            {
                kernel.Post(new AdvanceCoreTimeCommand { UtcNanoseconds = bar.EndTimestamp.Value });
            }

            kernel.Post(new BarMarketDataEvent
            {
                Envelope = new EventEnvelope
                {
                    EventId = EventId.New(),
                    EventTimestampNs = bar.StartTimestamp.Value,
                    ReceiveTimestampNs = bar.EndTimestamp.Value,
                    Source = "ReplayDriver",
                },
                Kind = MarketDataEventKind.BarClosed,
                Bar = bar,
            });
            await kernel.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}