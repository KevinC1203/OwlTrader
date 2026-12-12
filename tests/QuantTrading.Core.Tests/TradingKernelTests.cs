namespace QuantTrading.Core.Tests;

using QuantTrading.Backtest;
using QuantTrading.Core.EventLoop;
using QuantTrading.Core.Kernel;
using QuantTrading.Domain;
using QuantTrading.Risk;

public sealed class TradingKernelTests
{
    [Fact]
    public async Task Kernel_submit_order_runs_on_core_thread()
    {
        var coreFlags = new List<bool>();
        await using var kernel = TradingKernel.Create(new TradingKernelOptions
        {
            Clock = new QuantTrading.Core.Clock.BacktestClock(0),
            AccountId = new AccountId("test"),
            RiskLimits = new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 },
            ShutdownToken = CancellationToken.None,
            ExecutionClient = new SimulatedExecutionClient(),
            OnSimulatedSubmitLogged = _ => coreFlags.Add(CoreThreadContext.IsCoreThread),
        });
        await kernel.StartAsync(CancellationToken.None).ConfigureAwait(true);
        kernel.Post(new SubmitOrderCommand
        {
            Request = new OrderRequest
            {
                InstrumentId = new InstrumentId("TX"),
                Side = OrderSide.Buy,
                OrderType = OrderType.Limit,
                Quantity = new Quantity(1),
                LimitPrice = new Price(100),
                StrategyId = new StrategyId("t"),
                ClientOrderId = new ClientOrderId("c1"),
            },
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = 0,
        });
        for (var attempt = 0; attempt < 100 && coreFlags.Count == 0; attempt++)
        {
            await kernel.FlushAsync(CancellationToken.None).ConfigureAwait(true);
            await Task.Delay(5, CancellationToken.None).ConfigureAwait(true);
        }

        Assert.Contains(true, coreFlags);
        await kernel.StopAsync(CancellationToken.None).ConfigureAwait(true);
    }
}