namespace QuantTrading.Core.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Core.Kernel;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.Risk;

public sealed class UnknownReconciliationWorkerTests
{
    [Fact]
    public async Task REQ002_AC11_background_reconciliation_resolves_unknown_to_filled()
    {
        var query = new StubBrokerOrderQuery((_, _) =>
            Task.FromResult<BrokerOrderSnapshot?>(new BrokerOrderSnapshot
            {
                ClientOrderId = new ClientOrderId("rc1"),
                BrokerStatus = 50,
                BrokerFilledLot = 5,
            }));

        await using var kernel = TradingKernel.Create(new TradingKernelOptions
        {
            Clock = new QuantTrading.Core.Clock.LiveClock(),
            AccountId = new AccountId("integration"),
            RiskLimits = new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 },
            ShutdownToken = CancellationToken.None,
            ExecutionClient = new FubonFixtureExecutionAdapter(_ => { }),
            BrokerOrderQuery = query,
            ReconciliationOptions = ExecutionReconciliationOptions.GovernanceDefault,
            OrderIdFactory = req => new OrderId($"rc-{req.ClientOrderId.Value}"),
        });

        await kernel.StartAsync(CancellationToken.None).ConfigureAwait(true);
        var orderId = new OrderId("rc-rc1");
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
                ClientOrderId = new ClientOrderId("rc1"),
            },
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = kernel.Clock.UtcNowNs,
        });
        kernel.Post(new BrokerOrderUnknownIngress(orderId, "timeout"));

        for (var attempt = 0; attempt < 300; attempt++)
        {
            await kernel.FlushAsync(CancellationToken.None).ConfigureAwait(true);
            var order = kernel.Execution.GetOrder(orderId);
            if (order?.Status == OrderStatus.Filled)
            {
                Assert.Equal(5, order.FilledQuantity.Value);
                return;
            }

            await Task.Delay(10, CancellationToken.None).ConfigureAwait(true);
        }

        Assert.Fail("Reconciliation worker did not resolve Unknown order to Filled.");
    }

    private sealed class StubBrokerOrderQuery(Func<AccountId, ClientOrderId, Task<BrokerOrderSnapshot?>> handler) : IBrokerOrderQuery
    {
        public Task<BrokerOrderSnapshot?> TryGetByClientOrderIdAsync(
            AccountId accountId,
            ClientOrderId clientOrderId,
            CancellationToken cancellationToken) =>
            handler(accountId, clientOrderId);
    }
}