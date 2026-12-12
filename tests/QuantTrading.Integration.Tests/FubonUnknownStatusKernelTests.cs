namespace QuantTrading.Integration.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Core.Kernel;
using QuantTrading.Domain;
using QuantTrading.Risk;

public sealed class FubonUnknownStatusKernelTests
{
    [Fact]
    public async Task REQ002_AC19_Status9_ingress_moves_order_to_Unknown()
    {
        TradingKernel? kernelRef = null;
        var publisher = new FubonIngressPublisher(e => kernelRef!.Post(e));
        var execution = new FubonFixtureExecutionAdapter(e => kernelRef!.Post(e));
        await using var kernel = TradingKernel.Create(new TradingKernelOptions
        {
            Clock = new QuantTrading.Core.Clock.LiveClock(),
            AccountId = new AccountId("integration"),
            RiskLimits = new RiskLimits { MaxNetPosition = 5, MaxOrderQuantity = 5 },
            ShutdownToken = CancellationToken.None,
            ExecutionClient = execution,
            OrderIdFactory = req => new OrderId($"ux-{req.ClientOrderId.Value}"),
        });
        kernelRef = kernel;
        await kernel.StartAsync(CancellationToken.None).ConfigureAwait(true);

        var orderId = new OrderId("ux-u1");
        kernel.Post(new SubmitOrderCommand
        {
            Request = new OrderRequest
            {
                InstrumentId = new InstrumentId("TX"),
                Side = OrderSide.Buy,
                OrderType = OrderType.Limit,
                Quantity = new Quantity(5),
                LimitPrice = new Price(100),
                StrategyId = new StrategyId("integration"),
                AccountId = new AccountId("integration"),
                ClientOrderId = new ClientOrderId("u1"),
            },
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = kernel.Clock.UtcNowNs,
        });

        for (var attempt = 0; attempt < 100; attempt++)
        {
            await kernel.FlushAsync(CancellationToken.None).ConfigureAwait(true);
            var order = kernel.Execution.GetOrder(orderId);
            if (order?.Status == OrderStatus.Accepted)
            {
                break;
            }

            await Task.Delay(10, CancellationToken.None).ConfigureAwait(true);
        }

        publisher.PublishStatus(9, orderId, OrderStatus.Accepted, 0);
        for (var attempt = 0; attempt < 50; attempt++)
        {
            await kernel.FlushAsync(CancellationToken.None).ConfigureAwait(true);
            var order = kernel.Execution.GetOrder(orderId);
            if (order?.Status == OrderStatus.Unknown)
            {
                Assert.Equal(5, order.LeavesQuantity.Value);
                return;
            }

            await Task.Delay(10, CancellationToken.None).ConfigureAwait(true);
        }

        Assert.Fail("Order did not reach Unknown after status 9 ingress.");
    }
}