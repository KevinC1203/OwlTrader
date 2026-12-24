namespace QuantTrading.Core.Tests;

using QuantTrading.Backtest;
using QuantTrading.Core.Kernel;
using QuantTrading.Domain;
using QuantTrading.Risk;

public sealed class DeterministicReplayTests
{
    [Fact]
    public async Task REQ009_INV_DET_1_same_commands_yield_identical_terminal_order_status()
    {
        var first = await RunSingleSubmitAsync().ConfigureAwait(true);
        var second = await RunSingleSubmitAsync().ConfigureAwait(true);
        Assert.Equal(first, second);
    }

    private static async Task<OrderStatus?> RunSingleSubmitAsync()
    {
        await using var kernel = TradingKernel.Create(new TradingKernelOptions
        {
            Clock = new QuantTrading.Core.Clock.BacktestClock(1),
            AccountId = new AccountId("bt"),
            RiskLimits = new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 },
            ShutdownToken = CancellationToken.None,
            ExecutionClient = new SimulatedExecutionClient(),
            OrderIdFactory = req => new OrderId($"det-{req.ClientOrderId.Value}"),
        });

        await kernel.StartAsync(CancellationToken.None).ConfigureAwait(true);
        kernel.Post(new SubmitOrderCommand
        {
            Request = new OrderRequest
            {
                InstrumentId = new InstrumentId("TX-202612"),
                Side = OrderSide.Buy,
                OrderType = OrderType.Limit,
                Quantity = new Quantity(1),
                LimitPrice = new Price(100),
                StrategyId = new StrategyId("det"),
                ClientOrderId = new ClientOrderId("c1"),
            },
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = 1,
        });
        var orderId = new OrderId("det-c1");
        for (var attempt = 0; attempt < 100; attempt++)
        {
            await kernel.FlushAsync(CancellationToken.None).ConfigureAwait(true);
            var status = kernel.Execution.GetOrder(orderId)?.Status;
            if (status is OrderStatus.Accepted or OrderStatus.Denied or OrderStatus.Rejected)
            {
                return status.Value;
            }

            await Task.Delay(5, CancellationToken.None).ConfigureAwait(true);
        }

        return kernel.Execution.GetOrder(orderId)?.Status
            ?? throw new InvalidOperationException($"Order {orderId.Value} was not created.");
    }
}