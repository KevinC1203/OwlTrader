namespace QuantTrading.Application;

using QuantTrading.Abstractions;
using QuantTrading.Domain;
using QuantTrading.Live;
using QuantTrading.Live.MarketData;
using QuantTrading.Risk;

public sealed class TradingApplicationService : ITradingApplicationService
{
    private SimulationRuntime? _simulation;
    private LiveRuntime? _live;

    public Task StartSimulationAsync(CancellationToken cancellationToken) =>
        StartSimulationAsync(SimulationMarketDataMode.FakeLiveWebSocket, null, SampleTrade(), cancellationToken);

    public Task StartSimulationReplayAsync(IReadOnlyList<Bar> bars, CancellationToken cancellationToken) =>
        StartSimulationAsync(SimulationMarketDataMode.ReplayBars, bars, null, cancellationToken);

    public Task StartLiveAsync(CancellationToken cancellationToken)
    {
        _live?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _live = LiveRuntime.Create(
            new Strategies.NoOpLiveStrategy(),
            DefaultRiskLimits(),
            [SampleTradeEvent()]);
        return _live.RunAsync(cancellationToken);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_simulation is not null)
        {
            await _simulation.DisposeAsync().ConfigureAwait(false);
            _simulation = null;
        }

        if (_live is not null)
        {
            await _live.DisposeAsync().ConfigureAwait(false);
            _live = null;
        }
    }

    public Task SubmitManualOrderAsync(OrderRequest request, CancellationToken cancellationToken)
    {
        var kernel = (_simulation?.Kernel ?? _live?.Kernel)
            ?? throw new InvalidOperationException("No runtime is active.");
        kernel.Post(new SubmitOrderCommand
        {
            Request = request,
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = kernel.Clock.UtcNowNs,
        });
        return kernel.FlushAsync(cancellationToken);
    }

    private async Task StartSimulationAsync(
        SimulationMarketDataMode mode,
        IReadOnlyList<Bar>? bars,
        TradeTick? trade,
        CancellationToken cancellationToken)
    {
        await StopAsync(cancellationToken).ConfigureAwait(false);
        _simulation = SimulationRuntime.Create(
            mode,
            bars,
            trade,
            new Strategies.NoOpLiveStrategy(),
            DefaultRiskLimits());
        await _simulation.RunAsync(cancellationToken).ConfigureAwait(false);
    }

    private static RiskLimits DefaultRiskLimits() =>
        new() { MaxNetPosition = 20, MaxOrderQuantity = 100 };

    private static TradeTick SampleTrade() =>
        new()
        {
            InstrumentId = new InstrumentId("TX"),
            Price = new Price(20000),
            Quantity = new Quantity(1),
            EventTimestamp = new UtcNanoseconds(1),
            ReceiveTimestamp = new UtcNanoseconds(2),
        };

    private static TradeMarketDataEvent SampleTradeEvent() =>
        new()
        {
            Envelope = new EventEnvelope
            {
                EventId = EventId.New(),
                EventTimestampNs = 1,
                ReceiveTimestampNs = 2,
                Source = "LiveFixture",
            },
            Kind = MarketDataEventKind.TradeReceived,
            Trade = SampleTrade(),
        };
}