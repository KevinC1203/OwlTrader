using QuantTrading.Backtest;
using QuantTrading.Core.Kernel;
using QuantTrading.Domain;
using QuantTrading.Risk;

namespace QuantTrading.Core.Tests;

public sealed class TradingSessionEndedCommandTests
{
    [Fact]
    public async Task REQ002_STM024_TradingSessionEnded_expires_rod_orders_on_core()
    {
        await using var kernel = TradingKernel.Create(new TradingKernelOptions
        {
            Clock = new QuantTrading.Core.Clock.BacktestClock(0),
            AccountId = new AccountId("test"),
            RiskLimits = new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 },
            ShutdownToken = CancellationToken.None,
            ExecutionClient = new SimulatedExecutionClient(),
        });
        await kernel.StartAsync(CancellationToken.None).ConfigureAwait(true);

        kernel.Post(new SubmitOrderCommand
        {
            Request = new OrderRequest
            {
                InstrumentId = new InstrumentId("TX"),
                Side = OrderSide.Buy,
                OrderType = OrderType.Limit,
                Quantity = new Quantity(5),
                LimitPrice = new Price(20_000),
                TimeInForce = TimeInForce.Day,
                StrategyId = new StrategyId("t"),
                ClientOrderId = new ClientOrderId("c1"),
            },
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = 1,
        });
        OrderId orderId = default;
        for (var attempt = 0; attempt < 50; attempt++)
        {
            await kernel.FlushAsync(CancellationToken.None).ConfigureAwait(true);
            var open = kernel.Execution.GetOpenOrders();
            if (open.Count == 1)
            {
                orderId = open[0].OrderId;
                break;
            }

            await Task.Delay(10, CancellationToken.None).ConfigureAwait(true);
        }

        Assert.NotEqual(default, orderId);

        kernel.Post(new TradingSessionEndedCommand { EventTimestampNs = 2 });
        await kernel.FlushAsync(CancellationToken.None).ConfigureAwait(true);

        var order = kernel.Execution.GetOrder(orderId);
        Assert.NotNull(order);
        Assert.Equal(OrderStatus.Expired, order!.Status);
        Assert.Equal(0, order.LeavesQuantity.Value);
        Assert.Equal(5, order.ClosedQuantity.Value);
        await kernel.StopAsync(CancellationToken.None).ConfigureAwait(true);
    }
}