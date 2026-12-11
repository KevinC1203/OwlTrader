namespace QuantTrading.Live;

using QuantTrading.Abstractions;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Core.Clock;
using QuantTrading.Core.Kernel;
using QuantTrading.Domain;
using QuantTrading.Risk;

public sealed class LiveRuntime : IAsyncDisposable
{
    private readonly TradingKernel _kernel;
    private readonly FubonFixtureMarketDataAdapter _marketData;
    private readonly CancellationTokenSource _cts = new();

    private LiveRuntime(TradingKernel kernel, FubonFixtureMarketDataAdapter marketData)
    {
        _kernel = kernel;
        _marketData = marketData;
    }

    public ITradingKernel Kernel => _kernel;

    public static LiveRuntime Create(
        IStrategy strategy,
        RiskLimits riskLimits,
        IEnumerable<MarketDataEvent> scriptedMarketEvents)
    {
        TradingKernel? kernelRef = null;
        var events = scriptedMarketEvents.ToList();
        var marketData = new FubonFixtureMarketDataAdapter(
            _ => Replay(events),
            e => kernelRef!.Post(e));

        var execution = new FubonFixtureExecutionAdapter(e => kernelRef!.Post(e));

        var kernel = TradingKernel.Create(new TradingKernelOptions
        {
            Clock = new LiveClock(),
            AccountId = new AccountId("live"),
            RiskLimits = riskLimits,
            ShutdownToken = CancellationToken.None,
            ExecutionClient = execution,
        });
        kernelRef = kernel;
        foreach (var marketEvent in events)
        {
            switch (marketEvent)
            {
                case TradeMarketDataEvent tradeEvent:
                    kernel.DataEngine.Subscribe(tradeEvent.Trade.InstrumentId, MarketDataType.Trade);
                    break;
                case QuoteMarketDataEvent quoteEvent:
                    kernel.DataEngine.Subscribe(quoteEvent.Quote.InstrumentId, MarketDataType.Quote);
                    break;
                case BarMarketDataEvent barEvent:
                    kernel.DataEngine.Subscribe(barEvent.Bar.InstrumentId, MarketDataType.Bar);
                    break;
            }
        }

        kernel.RiskEngine.DisableTrading("Live startup reconciliation required.");
        kernel.AttachStrategy(strategy);
        return new LiveRuntime(kernel, marketData);
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await _kernel.StartAsync(cancellationToken).ConfigureAwait(false);
        await _marketData.PumpAsync(cancellationToken).ConfigureAwait(false);
        await _kernel.FlushAsync(cancellationToken).ConfigureAwait(false);
        _kernel.DetachStrategy();
        await _kernel.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    public void EnableTradingAfterReconcile() => _kernel.RiskEngine.EnableTrading();

    public ValueTask DisposeAsync() => _kernel.DisposeAsync();

    private static async IAsyncEnumerable<MarketDataEvent> Replay(IReadOnlyList<MarketDataEvent> events)
    {
        foreach (var e in events)
        {
            yield return e;
            await Task.Yield();
        }
    }
}