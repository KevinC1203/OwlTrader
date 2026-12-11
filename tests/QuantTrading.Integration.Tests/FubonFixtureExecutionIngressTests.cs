namespace QuantTrading.Integration.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Core.Kernel;
using QuantTrading.Domain;
using QuantTrading.Risk;

public sealed class FubonFixtureExecutionIngressTests
{
    [Fact]
    public async Task Fixture_adapter_accept_and_fill_update_portfolio_via_post_only()
    {
        TradingKernel? kernelRef = null;
        var execution = new FubonFixtureExecutionAdapter(e => kernelRef!.Post(e));
        await using var kernel = TradingKernel.Create(new TradingKernelOptions
        {
            Clock = new QuantTrading.Core.Clock.LiveClock(),
            AccountId = new AccountId("integration"),
            RiskLimits = new RiskLimits { MaxNetPosition = 5, MaxOrderQuantity = 5 },
            ShutdownToken = CancellationToken.None,
            ExecutionClient = execution,
            OrderIdFactory = req => new OrderId($"fx-{req.ClientOrderId.Value}"),
        });
        kernelRef = kernel;
        await kernel.StartAsync(CancellationToken.None).ConfigureAwait(true);

        var orderId = new OrderId("fx-manual1");
        kernel.Post(new SubmitOrderCommand
        {
            Request = new OrderRequest
            {
                InstrumentId = new InstrumentId("TX"),
                Side = OrderSide.Buy,
                OrderType = OrderType.Limit,
                Quantity = new Quantity(1),
                LimitPrice = new Price(100),
                StrategyId = new StrategyId("integration"),
                AccountId = new AccountId("integration"),
                ClientOrderId = new ClientOrderId("manual1"),
            },
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = kernel.Clock.UtcNowNs,
        });
        Order? order = null;
        for (var attempt = 0; attempt < 200; attempt++)
        {
            await kernel.FlushAsync(CancellationToken.None).ConfigureAwait(true);
            order = kernel.Execution.GetOrder(orderId);
            if (order?.Status is OrderStatus.Accepted or OrderStatus.PartiallyFilled or OrderStatus.Filled)
            {
                break;
            }

            await Task.Delay(20, CancellationToken.None).ConfigureAwait(true);
        }

        Assert.NotNull(order);
        Assert.Equal(OrderStatus.Accepted, order!.Status);

        var fill = new Fill
        {
            FillId = new FillId("fx-fill-1"),
            OrderId = orderId,
            InstrumentId = new InstrumentId("TX"),
            Price = new Price(100),
            Quantity = new Quantity(1),
            Side = OrderSide.Buy,
            Commission = Money.Zero,
            Currency = "TWD",
            EventTimestamp = new UtcNanoseconds(1),
            ReceiveTimestamp = new UtcNanoseconds(2),
        };
        kernel.Post(new BrokerFillReceivedIngress(fill, fill.FillId.Value));
        for (var attempt = 0; attempt < 50; attempt++)
        {
            await kernel.FlushAsync(CancellationToken.None).ConfigureAwait(true);
            var positionProbe = kernel.Portfolio.GetPosition(new AccountId("integration"), new InstrumentId("TX"));
            if (positionProbe is not null)
            {
                break;
            }

            await Task.Delay(10, CancellationToken.None).ConfigureAwait(true);
        }

        var position = kernel.Portfolio.GetPosition(new AccountId("integration"), new InstrumentId("TX"));
        Assert.NotNull(position);
        Assert.Equal(1, position.Quantity.Value);
    }
}