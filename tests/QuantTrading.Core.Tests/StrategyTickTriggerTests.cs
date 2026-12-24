namespace QuantTrading.Core.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Backtest;
using QuantTrading.Core.Kernel;
using QuantTrading.Domain;
using QuantTrading.Risk;

public sealed class StrategyTickTriggerTests
{
    [Fact]
    public async Task Kernel_invokes_OnTrade_not_OnBar_when_both_streamed()
    {
        var probe = new MarketDataProbeStrategy();
        var kernel = TradingKernel.Create(new TradingKernelOptions
        {
            Clock = new QuantTrading.Core.Clock.BacktestClock(0),
            AccountId = new AccountId("test"),
            RiskLimits = new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 },
            ShutdownToken = CancellationToken.None,
            ExecutionClient = new SimulatedExecutionClient(),
        });

        kernel.AttachStrategy(probe);
        await kernel.StartAsync(CancellationToken.None);
        kernel.DataEngine.Subscribe(new InstrumentId("TX"), MarketDataType.Trade);
        kernel.DataEngine.Subscribe(new InstrumentId("TX"), MarketDataType.Bar);
        await kernel.FlushAsync(CancellationToken.None);

        var trade = new TradeTick
        {
            InstrumentId = new InstrumentId("TX"),
            Price = new Price(100),
            Quantity = new Quantity(1),
            EventTimestamp = new UtcNanoseconds(1_000),
            ReceiveTimestamp = new UtcNanoseconds(1_001),
        };
        kernel.Post(new TradeMarketDataEvent
        {
            Envelope = new EventEnvelope
            {
                EventId = EventId.New(),
                EventTimestampNs = 1_000,
                ReceiveTimestampNs = 1_001,
                Source = "test",
            },
            Kind = MarketDataEventKind.TradeReceived,
            Trade = trade,
        });
        for (var attempt = 0; attempt < 20 && probe.TradeCount == 0; attempt++)
        {
            await kernel.FlushAsync(CancellationToken.None);
        }

        Assert.Equal(1, probe.TradeCount);
        Assert.Equal(0, probe.BarCount);
        Assert.NotNull(kernel.MarketData.GetLastBar(new InstrumentId("TX"), new BarType("1m")));

        kernel.DetachStrategy();
        await kernel.StopAsync(CancellationToken.None);
    }

    private sealed class MarketDataProbeStrategy : IStrategy
    {
        public int TradeCount { get; private set; }

        public int BarCount { get; private set; }

        public string StrategyId => "probe";

        public void OnStart(IStrategyContext context) =>
            context.Subscribe(new InstrumentId("TX"), MarketDataType.Trade);

        public void OnQuote(QuoteTick quote)
        {
        }

        public void OnTrade(TradeTick trade) => TradeCount++;

        public void OnBar(Bar bar) => BarCount++;

        public void OnOrderEvent(OrderEvent orderEvent)
        {
        }

        public void OnStop()
        {
        }
    }
}