namespace QuantTrading.Live;

using QuantTrading.Abstractions;
using QuantTrading.Backtest;
using QuantTrading.Core.Clock;
using QuantTrading.Core.Kernel;
using QuantTrading.Domain;
using QuantTrading.Live.MarketData;
using QuantTrading.Risk;

public enum SimulationMarketDataMode
{
    ReplayTrades,
    FakeLiveWebSocket,
}

public sealed class SimulationRuntime : IAsyncDisposable
{
    private readonly TradingKernel _kernel;
    private readonly IMarketDataDriver _marketDataDriver;
    private readonly CancellationTokenSource _cts = new();

    private SimulationRuntime(TradingKernel kernel, IMarketDataDriver marketDataDriver)
    {
        _kernel = kernel;
        _marketDataDriver = marketDataDriver;
    }

    public ITradingKernel Kernel => _kernel;

    public static SimulationRuntime Create(
        SimulationMarketDataMode mode,
        IReadOnlyList<TradeTick>? replayTrades,
        TradeTick? fakeTrade,
        IStrategy strategy,
        RiskLimits riskLimits)
    {
        IClock clock = mode == SimulationMarketDataMode.ReplayTrades
            ? new BacktestClock(0)
            : new QuantTrading.Core.Clock.LiveClock();

        var kernel = TradingKernel.Create(new TradingKernelOptions
        {
            Clock = clock,
            AccountId = new AccountId("simulation"),
            RiskLimits = riskLimits,
            ShutdownToken = CancellationToken.None,
            ExecutionClient = new SimulatedExecutionClient(),
        });
        kernel.AttachStrategy(strategy);

        IMarketDataDriver driver = mode switch
        {
            SimulationMarketDataMode.ReplayTrades => new ReplayTradeMarketDataDriver(
                replayTrades ?? throw new ArgumentException("Replay trades required.", nameof(replayTrades))),
            SimulationMarketDataMode.FakeLiveWebSocket => new FakeLiveWebSocketMarketDataDriver(
                fakeTrade ?? throw new ArgumentException("Fake trade required.", nameof(fakeTrade))),
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };

        return new SimulationRuntime(kernel, driver);
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await _kernel.StartAsync(cancellationToken).ConfigureAwait(false);
        await _marketDataDriver.RunAsync(_kernel, cancellationToken).ConfigureAwait(false);
        _kernel.DetachStrategy();
        await _kernel.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync() => _kernel.DisposeAsync();
}