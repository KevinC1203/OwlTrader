namespace QuantTrading.Live.Tests;

using QuantTrading.Backtest.Strategies;
using QuantTrading.Domain;
using QuantTrading.Live;
using QuantTrading.Risk;

public sealed class SimulationRuntimeTests
{
    [Fact]
    public async Task Simulation_fake_websocket_posts_trade_to_kernel()
    {
        var trade = new TradeTick
        {
            InstrumentId = new InstrumentId("TX"),
            Price = new Price(20000),
            Quantity = new Quantity(1),
            EventTimestamp = new UtcNanoseconds(10),
            ReceiveTimestamp = new UtcNanoseconds(11),
        };
        await using var runtime = SimulationRuntime.Create(
            SimulationMarketDataMode.FakeLiveWebSocket,
            null,
            trade,
            new LimitOnFirstBarStrategy(new InstrumentId("TX"), 20000),
            new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 });
        await runtime.RunAsync(CancellationToken.None).ConfigureAwait(true);
        var last = runtime.Kernel.MarketData.GetLastTrade(new InstrumentId("TX"));
        Assert.NotNull(last);
        Assert.Equal(20000, last.Price.Value);
    }

    [Fact]
    public async Task Simulation_replay_bars_can_submit_order()
    {
        var bars = new[]
        {
            MkBar(1, 20000),
        };
        await using var runtime = SimulationRuntime.Create(
            SimulationMarketDataMode.ReplayBars,
            bars,
            null,
            new LimitOnFirstBarStrategy(new InstrumentId("TX"), 20000),
            new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 });
        await runtime.RunAsync(CancellationToken.None).ConfigureAwait(true);
        Assert.NotEmpty(runtime.Kernel.Execution.GetOpenOrders());
    }

    private static Bar MkBar(int index, decimal close) =>
        new()
        {
            InstrumentId = new InstrumentId("TX"),
            BarType = new BarType("1m"),
            Open = new Price(close),
            High = new Price(close + 1),
            Low = new Price(close - 1),
            Close = new Price(close),
            Volume = new Quantity(1),
            StartTimestamp = new UtcNanoseconds(index * 1000L),
            EndTimestamp = new UtcNanoseconds(index * 1000L + 999),
            IsClosed = true,
            Source = "test",
        };
}