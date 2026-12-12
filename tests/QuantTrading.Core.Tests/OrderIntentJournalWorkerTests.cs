namespace QuantTrading.Core.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Core.Execution;
using QuantTrading.Core.Kernel;
using QuantTrading.Domain;
using QuantTrading.Risk;

public sealed class OrderIntentJournalWorkerTests
{
    [Fact]
    public async Task ADR006_journal_failure_skips_broker_submit_and_marks_unknown()
    {
        var execution = new CountingExecutionClient();
        await using var kernel = TradingKernel.Create(new TradingKernelOptions
        {
            Clock = new QuantTrading.Core.Clock.LiveClock(),
            AccountId = new AccountId("integration"),
            RiskLimits = new RiskLimits { MaxNetPosition = 5, MaxOrderQuantity = 5 },
            ShutdownToken = CancellationToken.None,
            ExecutionClient = execution,
            EventJournal = new FailingJournal(),
            OrderIdFactory = req => new OrderId($"j-{req.ClientOrderId.Value}"),
        });
        await kernel.StartAsync(CancellationToken.None).ConfigureAwait(true);

        var orderId = new OrderId("j-journal1");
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
                ClientOrderId = new ClientOrderId("journal1"),
            },
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = kernel.Clock.UtcNowNs,
        });

        for (var attempt = 0; attempt < 200; attempt++)
        {
            await kernel.FlushAsync(CancellationToken.None).ConfigureAwait(true);
            var order = kernel.Execution.GetOrder(orderId);
            if (order?.Status == OrderStatus.Unknown)
            {
                Assert.Equal(0, execution.SubmitCount);
                Assert.Contains("journal", order.RejectReason ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                return;
            }

            await Task.Delay(10, CancellationToken.None).ConfigureAwait(true);
        }

        Assert.Fail("Order did not transition to Unknown when journal write failed.");
    }

    private sealed class CountingExecutionClient : IExecutionClient
    {
        public int SubmitCount { get; private set; }

        public Task ConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task DisconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SubmitOrderAsync(Order order, CancellationToken cancellationToken)
        {
            SubmitCount++;
            return Task.CompletedTask;
        }

        public Task CancelOrderAsync(OrderId orderId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task ModifyOrderAsync(OrderId orderId, OrderModification modification, CancellationToken cancellationToken) =>
            Task.FromException(new NotSupportedException());

        public Task QueryOpenOrdersAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task QueryPositionsAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task QueryAccountAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FailingJournal : ITradingEventJournal
    {
        public Task AppendAsync(TradingJournalRecord record, CancellationToken cancellationToken) =>
            throw new IOException("disk full");

        public Task<IReadOnlyList<TradingJournalRecord>> ReadAllAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TradingJournalRecord>>(Array.Empty<TradingJournalRecord>());
    }
}