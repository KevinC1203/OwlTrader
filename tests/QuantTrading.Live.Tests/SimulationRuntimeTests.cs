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
            new LimitOnFirstTradeStrategy(new InstrumentId("TX"), 20000, new AccountId("simulation")),
            new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 });
        await runtime.RunAsync(CancellationToken.None);
        var last = runtime.Kernel.MarketData.GetLastTrade(new InstrumentId("TX"));
        Assert.NotNull(last);
        Assert.Equal(20000, last.Price.Value);
    }

    [Fact]
    public async Task Simulation_replay_trades_can_submit_order()
    {
        var trades = new[]
        {
            new TradeTick
            {
                InstrumentId = new InstrumentId("TX"),
                Price = new Price(20000),
                Quantity = new Quantity(1),
                EventTimestamp = new UtcNanoseconds(1000),
                ReceiveTimestamp = new UtcNanoseconds(1001),
            },
        };
        await using var runtime = SimulationRuntime.Create(
            SimulationMarketDataMode.ReplayTrades,
            trades,
            null,
            new LimitOnFirstTradeStrategy(new InstrumentId("TX"), 20000, new AccountId("simulation")),
            new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 });
        await runtime.RunAsync(CancellationToken.None);
        Assert.NotEmpty(runtime.Kernel.Execution.GetOpenOrders());
    }
}