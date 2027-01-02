namespace QuantTrading.Charts.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Abstractions.RuntimeLogging;
using QuantTrading.Charts;
using QuantTrading.Charts.Logging;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.Portfolio;

public sealed class ChartTradingServiceLoggingTests
{
    [Fact]
    public async Task REQ_ChartTrading_BrokerFillQueryFailure_LogsErrorAndSurfacesSyncWarning()
    {
        var logs = new RuntimeLogStore();
        var trading = new BrokerQueryFailTrading();
        var service = new ChartTradingService(trading, "TAIFEX") { Logs = logs };

        var snapshot = await service.GetSnapshotAsync(new AccountId("acct"), CancellationToken.None);

        Assert.NotNull(snapshot.SyncWarning);
        Assert.Contains("Recent fills", snapshot.SyncWarning, StringComparison.Ordinal);
        Assert.Contains("未授權", snapshot.SyncWarning, StringComparison.Ordinal);
        Assert.NotEmpty(snapshot.Orders);

        var errors = logs.Query(new RuntimeLogQueryOptions(
            Category: RuntimeLogCategory.Api,
            MinLevel: RuntimeLogLevel.Error,
            Limit: 20));
        Assert.Contains(errors, e => e.Message.Contains("QueryRecentFills", StringComparison.Ordinal));
    }

    [Fact]
    public async Task REQ_ChartTrading_PlaceOrderRejected_LogsApiError()
    {
        var logs = new RuntimeLogStore();
        var trading = new RejectingManualTrading();
        var service = new ChartTradingService(trading, "TAIFEX") { Logs = logs };

        var result = await service.PlaceOrderAsync(
            new ChartPlaceOrderRequest("TX-202601", "TAIFEX", "BUY", "LIMIT", 1m, 100m, null, "acct", ""),
            CancellationToken.None);

        Assert.False(result.Accepted);
        var errors = logs.Query(new RuntimeLogQueryOptions(
            Category: RuntimeLogCategory.Api,
            MinLevel: RuntimeLogLevel.Error,
            Limit: 10));
        Assert.Contains(errors, e => e.Message.Contains("rejected", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class BrokerQueryFailTrading : ITradingApplicationService
    {
        public bool IsRuntimeActive => true;

        public bool IsMultiBrokerLiveRuntimeActive => true;

        public IReadOnlyList<Order> GetOpenOrders(AccountId accountId) =>
        [
            new Order
            {
                OrderId = new OrderId("o1"),
                ClientOrderId = new ClientOrderId("c1"),
                AccountId = accountId,
                InstrumentId = new InstrumentId("TX-202601"),
                Side = OrderSide.Buy,
                OrderType = OrderType.Limit,
                OriginalQuantity = new Quantity(1),
                FilledQuantity = new Quantity(0),
                LeavesQuantity = new Quantity(1),
                ClosedQuantity = new Quantity(0),
                LimitPrice = new Price(100),
                TimeInForce = TimeInForce.Day,
                Status = OrderStatus.Accepted,
                StrategyId = new StrategyId("manual"),
                CreatedTimestamp = new UtcNanoseconds(1),
                UpdatedTimestamp = new UtcNanoseconds(1),
            },
        ];

        public IReadOnlyList<Fill> GetRecordedFills(AccountId accountId) => [];

        public IReadOnlyList<Order> GetOrdersWithFills(AccountId accountId) => [];

        public IReadOnlyList<Position> GetPositions(AccountId accountId) => [];

        public IReadOnlyList<TradingAccountBinding> GetTradingAccounts() =>
        [
            new TradingAccountBinding
            {
                AccountId = new AccountId("acct"),
                ExecutionClientId = new BrokerClientId("fubon"),
                DataClientId = new BrokerClientId("fubon"),
                DisplayName = "Acct",
            },
        ];

        public Task<IReadOnlyList<BrokerWorkingOrderSnapshot>> QueryBrokerWorkingOrdersAsync(
            AccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BrokerWorkingOrderSnapshot>>([]);

        public Task<IReadOnlyList<Fill>> QueryBrokerRecentFillsAsync(
            AccountId accountId,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("此 API KEY 未授權該功能");

        public Task<BrokerTradingSyncResult> SyncBrokerTradingStateAsync(
            AccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult(new BrokerTradingSyncResult(true));

        public ITradingKernel? TryGetActiveKernel() => null;

        public AccountSnapshot? GetAccountSnapshot(AccountId accountId) => null;

        public Task<ManualTradingResult> SubmitManualOrderAsync(OrderRequest request, CancellationToken cancellationToken) =>
            throw new NotImplementedException();

        public Task<ManualTradingResult> CancelManualOrderAsync(
            OrderId orderId,
            AccountId accountId,
            CancellationToken cancellationToken) =>
            throw new NotImplementedException();

        public Task<ManualTradingResult> ModifyManualOrderAsync(
            OrderId orderId,
            AccountId accountId,
            OrderModification modification,
            CancellationToken cancellationToken) =>
            throw new NotImplementedException();

        public Task StartSimulationAsync(CancellationToken cancellationToken) => throw new NotImplementedException();

        public Task StartLiveAsync(CancellationToken cancellationToken) => throw new NotImplementedException();

        public Task StartMultiBrokerDemoAsync(CancellationToken cancellationToken) => throw new NotImplementedException();

        public Task StartMultiBrokerAsync(MultiBrokerApplicationPaths paths, CancellationToken cancellationToken) =>
            throw new NotImplementedException();

        public Task StartFubonNeoLiveAsync(CancellationToken cancellationToken) => throw new NotImplementedException();

        public Task<bool> ReconcileBrokerPositionsAsync(AccountId accountId, CancellationToken cancellationToken) =>
            throw new NotImplementedException();

        public Task<BrokerMarginSnapshot?> GetBrokerMarginSnapshotAsync(
            AccountId accountId,
            CancellationToken cancellationToken) => throw new NotImplementedException();

        public Task SubscribeMarketDataAsync(
            AccountId accountId,
            InstrumentId instrumentId,
            MarketDataType dataType,
            CancellationToken cancellationToken) => throw new NotImplementedException();

        public Task UnsubscribeMarketDataAsync(
            AccountId accountId,
            InstrumentId instrumentId,
            MarketDataType dataType,
            CancellationToken cancellationToken) => Task.CompletedTask;

        public IDisposable AddOrderEventListener(Action<OrderEvent> listener) => NoOpDisposable.Instance;

        public MarketDataPoolHealthSnapshot? TryGetMarketDataPoolHealth() => null;

        public Task StopAsync(CancellationToken cancellationToken) => throw new NotImplementedException();
    }

    private sealed class RejectingManualTrading : ITradingApplicationService
    {
        public bool IsRuntimeActive => false;

        public bool IsMultiBrokerLiveRuntimeActive => false;

        public IReadOnlyList<Order> GetOpenOrders(AccountId accountId) => [];

        public IReadOnlyList<Fill> GetRecordedFills(AccountId accountId) => [];

        public IReadOnlyList<Order> GetOrdersWithFills(AccountId accountId) => [];

        public IReadOnlyList<Position> GetPositions(AccountId accountId) => [];

        public IReadOnlyList<TradingAccountBinding> GetTradingAccounts() =>
        [
            new TradingAccountBinding
            {
                AccountId = new AccountId("acct"),
                ExecutionClientId = new BrokerClientId("fubon"),
                DataClientId = new BrokerClientId("fubon"),
                DisplayName = "Acct",
            },
        ];

        public Task<IReadOnlyList<BrokerWorkingOrderSnapshot>> QueryBrokerWorkingOrdersAsync(
            AccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BrokerWorkingOrderSnapshot>>([]);

        public Task<IReadOnlyList<Fill>> QueryBrokerRecentFillsAsync(
            AccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Fill>>([]);

        public Task<BrokerTradingSyncResult> SyncBrokerTradingStateAsync(
            AccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult(new BrokerTradingSyncResult(true));

        public ITradingKernel? TryGetActiveKernel() => null;

        public AccountSnapshot? GetAccountSnapshot(AccountId accountId) => null;

        public Task<ManualTradingResult> SubmitManualOrderAsync(OrderRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(ManualTradingResult.Reject("BROKER_REJECT", "risk limit"));

        public Task<ManualTradingResult> CancelManualOrderAsync(
            OrderId orderId,
            AccountId accountId,
            CancellationToken cancellationToken) =>
            throw new NotImplementedException();

        public Task<ManualTradingResult> ModifyManualOrderAsync(
            OrderId orderId,
            AccountId accountId,
            OrderModification modification,
            CancellationToken cancellationToken) =>
            throw new NotImplementedException();

        public Task StartSimulationAsync(CancellationToken cancellationToken) => throw new NotImplementedException();

        public Task StartLiveAsync(CancellationToken cancellationToken) => throw new NotImplementedException();

        public Task StartMultiBrokerDemoAsync(CancellationToken cancellationToken) => throw new NotImplementedException();

        public Task StartMultiBrokerAsync(MultiBrokerApplicationPaths paths, CancellationToken cancellationToken) =>
            throw new NotImplementedException();

        public Task StartFubonNeoLiveAsync(CancellationToken cancellationToken) => throw new NotImplementedException();

        public Task<bool> ReconcileBrokerPositionsAsync(AccountId accountId, CancellationToken cancellationToken) =>
            throw new NotImplementedException();

        public Task<BrokerMarginSnapshot?> GetBrokerMarginSnapshotAsync(
            AccountId accountId,
            CancellationToken cancellationToken) => throw new NotImplementedException();

        public Task SubscribeMarketDataAsync(
            AccountId accountId,
            InstrumentId instrumentId,
            MarketDataType dataType,
            CancellationToken cancellationToken) => throw new NotImplementedException();

        public Task UnsubscribeMarketDataAsync(
            AccountId accountId,
            InstrumentId instrumentId,
            MarketDataType dataType,
            CancellationToken cancellationToken) => Task.CompletedTask;

        public IDisposable AddOrderEventListener(Action<OrderEvent> listener) => NoOpDisposable.Instance;

        public MarketDataPoolHealthSnapshot? TryGetMarketDataPoolHealth() => null;

        public Task StopAsync(CancellationToken cancellationToken) => throw new NotImplementedException();
    }

    private sealed class NoOpDisposable : IDisposable
    {
        public static NoOpDisposable Instance { get; } = new();

        public void Dispose()
        {
        }
    }
}