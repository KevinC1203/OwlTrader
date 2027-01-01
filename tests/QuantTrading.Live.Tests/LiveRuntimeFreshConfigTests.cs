namespace QuantTrading.Live.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Domain;
using QuantTrading.Live;

public sealed class LiveRuntimeFreshConfigTests
{
    private static string RepoPath(params string[] parts)
    {
        var segments = new List<string> { AppContext.BaseDirectory, "..", "..", "..", "..", ".." };
        segments.AddRange(parts);
        return Path.GetFullPath(Path.Combine(segments.ToArray()));
    }

    [Fact]
    public async Task REQ000_LiveRuntime_CreateFromConfig_AllowsTemplateConfigAndBlocksMissingOrderSymbolAtOrderTime()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"owl-live-fresh-{Guid.NewGuid():N}.db");
        var fakeExec = new RecordingExecutionClient();
        var config = new LiveRuntimeConfig
        {
            ConfigPaths = new LiveTradingConfigPaths
            {
                InstrumentsConfigPath = RepoPath("docs", "config", "instruments.taifex.json"),
                RiskLimitsPath = RepoPath("docs", "config", "risk.limits.paper.example.json"),
                HolidayCalendarPath = RepoPath("docs", "config", "taifex-holidays-2026.json"),
            },
            EventJournalDbPath = dbPath,
            AccountId = new AccountId("fubon-1-fut"),
            SessionKind = () => TradingSessionKind.Day,
        };

        try
        {
            await using var runtime = LiveRuntime.CreateFromConfig(
                config,
                fakeExec,
                new NoOpStrategy());
            await runtime.Kernel.StartAsync(CancellationToken.None).ConfigureAwait(true);
            runtime.EnableTradingAfterReconcile();

            var request = new OrderRequest
            {
                InstrumentId = new InstrumentId("TX-202612"),
                Side = OrderSide.Buy,
                OrderType = OrderType.Limit,
                Quantity = new Quantity(1m),
                LimitPrice = new Price(21000m),
                StrategyId = new StrategyId("manual"),
                AccountId = new AccountId("fubon-1-fut"),
                ClientOrderId = new ClientOrderId("ORD001"),
            };

            runtime.Kernel.Post(new SubmitOrderCommand
            {
                Request = request,
                CorrelationId = Guid.NewGuid(),
                CommandTimestampNs = runtime.Kernel.Clock.UtcNowNs,
            });
            await runtime.Kernel.FlushAsync(CancellationToken.None).ConfigureAwait(true);

            var orders = runtime.Kernel.Execution.GetOpenOrders();
            Assert.Empty(orders);
            Assert.Empty(fakeExec.Submitted);
            var kernel = Assert.IsType<QuantTrading.Core.Kernel.TradingKernel>(runtime.Kernel);
            var denied = kernel.TradingCache.GetAllOrders();
            var order = Assert.Single(denied);
            Assert.Equal(OrderStatus.Denied, order.Status);
            Assert.Contains("brokerSymbols.order", order.RejectReason, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (File.Exists(dbPath))
            {
                File.Delete(dbPath);
            }
        }
    }

    [Fact]
    public async Task REQ000_LiveRuntime_CreateFromConfig_AllowsOrderWhenProductHasOrderSymbolWhileOthersDoNot()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"owl-live-partial-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        var instrumentsPath = Path.Combine(tempRoot, "instruments.taifex.json");
        var templateJson = File.ReadAllText(RepoPath("docs", "config", "instruments.taifex.json"));
        // Populate brokerSymbols.order only for the first product (TX), leaving MTX/TMF/etc. null.
        var idx = templateJson.IndexOf("\"order\": null", StringComparison.Ordinal);
        Assert.True(idx > 0);
        var patchedJson = string.Concat(
            templateJson.AsSpan(0, idx),
            "\"order\": \"TXF\"",
            templateJson.AsSpan(idx + "\"order\": null".Length));
        File.WriteAllText(instrumentsPath, patchedJson);

        var dbPath = Path.Combine(tempRoot, "journal.db");
        var fakeExec = new RecordingExecutionClient();
        var config = new LiveRuntimeConfig
        {
            ConfigPaths = new LiveTradingConfigPaths
            {
                InstrumentsConfigPath = instrumentsPath,
                RiskLimitsPath = RepoPath("docs", "config", "risk.limits.paper.example.json"),
                HolidayCalendarPath = RepoPath("docs", "config", "taifex-holidays-2026.json"),
            },
            EventJournalDbPath = dbPath,
            AccountId = new AccountId("fubon-1-fut"),
            SessionKind = () => TradingSessionKind.Day,
        };

        try
        {
            await using var runtime = LiveRuntime.CreateFromConfig(
                config,
                fakeExec,
                new NoOpStrategy());
            await runtime.Kernel.StartAsync(CancellationToken.None).ConfigureAwait(true);
            runtime.EnableTradingAfterReconcile();

            runtime.Kernel.Post(new SubmitOrderCommand
            {
                Request = new OrderRequest
                {
                    InstrumentId = new InstrumentId("TX-202612"),
                    Side = OrderSide.Buy,
                    OrderType = OrderType.Limit,
                    Quantity = new Quantity(1m),
                    LimitPrice = new Price(21000m),
                    StrategyId = new StrategyId("manual"),
                    AccountId = new AccountId("fubon-1-fut"),
                    ClientOrderId = new ClientOrderId("TXOK01"),
                },
                CorrelationId = Guid.NewGuid(),
                CommandTimestampNs = runtime.Kernel.Clock.UtcNowNs,
            });
            runtime.Kernel.Post(new SubmitOrderCommand
            {
                Request = new OrderRequest
                {
                    InstrumentId = new InstrumentId("MTX-202612"),
                    Side = OrderSide.Buy,
                    OrderType = OrderType.Limit,
                    Quantity = new Quantity(1m),
                    LimitPrice = new Price(21000m),
                    StrategyId = new StrategyId("manual"),
                    AccountId = new AccountId("fubon-1-fut"),
                    ClientOrderId = new ClientOrderId("MTXNO1"),
                },
                CorrelationId = Guid.NewGuid(),
                CommandTimestampNs = runtime.Kernel.Clock.UtcNowNs,
            });

            await runtime.Kernel.FlushAsync(CancellationToken.None).ConfigureAwait(true);

            var kernel = Assert.IsType<QuantTrading.Core.Kernel.TradingKernel>(runtime.Kernel);
            var all = kernel.TradingCache.GetAllOrders();
            var txOrder = Assert.Single(all, o => o.ClientOrderId.Value == "TXOK01");
            var mtxOrder = Assert.Single(all, o => o.ClientOrderId.Value == "MTXNO1");
            Assert.NotEqual(OrderStatus.Denied, txOrder.Status);
            Assert.Equal(OrderStatus.Denied, mtxOrder.Status);
            Assert.Contains("brokerSymbols.order", mtxOrder.RejectReason, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private sealed class NoOpStrategy : IStrategy
    {
        public string StrategyId => "noop";

        public void OnStart(IStrategyContext context)
        {
        }

        public void OnQuote(QuoteTick quote)
        {
        }

        public void OnTrade(TradeTick trade)
        {
        }

        public void OnBar(Bar bar)
        {
        }

        public void OnOrderEvent(OrderEvent orderEvent)
        {
        }

        public void OnStop()
        {
        }
    }

    private sealed class RecordingExecutionClient : IExecutionClient
    {
        public List<Order> Submitted { get; } = [];

        public Task ConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task DisconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SubmitOrderAsync(Order order, CancellationToken cancellationToken)
        {
            Submitted.Add(order);
            return Task.CompletedTask;
        }

        public Task CancelOrderAsync(OrderId orderId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task ModifyOrderAsync(OrderId orderId, OrderModification modification, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task QueryOpenOrdersAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task QueryPositionsAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task QueryAccountAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
