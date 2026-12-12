namespace QuantTrading.Execution.Tests;

using QuantTrading.Backtest;
using QuantTrading.Core.Kernel;
using QuantTrading.Domain;
using QuantTrading.Risk;
using QuantTrading.TradingCalendar;

public sealed class OutrightInstrumentResolverKernelTests
{
    [Fact]
    public async Task REQ006_logical_TX_order_maps_to_outright_on_submit()
    {
        var instruments = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "docs", "config", "instruments.taifex.json"));
        var holidays = TaifexHolidayCalendar.LoadFromFile(Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "docs", "config", "taifex-holidays-2026.json")));
        var rollover = TaifexContractRollover.Load(instruments, holidays);
        var resolver = new TaifexOutrightInstrumentResolver(rollover);
        await using var kernel = TradingKernel.Create(new TradingKernelOptions
        {
            Clock = new QuantTrading.Core.Clock.BacktestClock(1),
            AccountId = new AccountId("bt"),
            RiskLimits = new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 },
            ShutdownToken = CancellationToken.None,
            ExecutionClient = new SimulatedExecutionClient(),
            OutrightInstrumentResolver = resolver,
            TradingDay = () => new DateOnly(2026, 12, 1),
            OrderIdFactory = req => new OrderId($"map-{req.ClientOrderId.Value}"),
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
                StrategyId = new StrategyId("s"),
                ClientOrderId = new ClientOrderId("r1"),
            },
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = 1,
        });
        Order? order = null;
        for (var attempt = 0; attempt < 50; attempt++)
        {
            await kernel.FlushAsync(CancellationToken.None).ConfigureAwait(true);
            order = kernel.Execution.GetOrder(new OrderId("map-r1"));
            if (order is not null)
            {
                break;
            }

            await Task.Delay(10, CancellationToken.None).ConfigureAwait(true);
        }

        Assert.NotNull(order);
        Assert.Equal("TX-202612", order!.InstrumentId.Value);
    }
}