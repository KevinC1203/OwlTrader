namespace QuantTrading.Charts.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Application;
using QuantTrading.Charts.Settings;
using QuantTrading.Domain;
using QuantTrading.Strategy;

public sealed class ChartStrategyLiveServiceRuntimeTests
{
    [Fact]
    public async Task REQ_ChartLiveEnable_RejectsSimulationOnlyRuntime()
    {
        var trading = new TradingApplicationService();
        await trading.StartSimulationAsync(CancellationToken.None);
        var service = CreateLiveService(trading);
        var entry = ChartStrategyService.CreateDefaultEntry("TX");
        entry.AccountId = "paper";
        entry.LiveTradingEnabled = true;

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ValidateLiveEnableAsync(entry, CancellationToken.None));
        Assert.Contains("Multi-broker live", ex.Message, StringComparison.Ordinal);
        await trading.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task REQ_ChartLivePut_OnStartFailure_RevertsLiveEnabledOnDisk()
    {
        var layoutRoot = Path.Combine(Path.GetTempPath(), $"owl-live-rollback-{Guid.NewGuid():N}");
        var repoRoot = FindRepoRoot();
        var layout = new DesktopConfigLayout(layoutRoot, repoRoot);
        var settings = new DesktopSettingsService(layout);
        var catalog = new QuantTrading.DataCatalog.ParquetDataCatalog(
            CatalogImportApplicationService.LoadCatalogOptions(layout.CatalogPath, repoRoot));
        var strategyCatalog = new StrategyCatalog();
        var chartStrategies = new ChartStrategyService(settings, repoRoot, catalog, strategyCatalog);
        var entry = ChartStrategyService.CreateDefaultEntry("TX");
        entry.AccountId = "paper";
        entry.LiveTradingEnabled = false;
        var previous = new ChartStrategyListDocument { SelectedEntryId = entry.Id, Entries = [entry] };
        chartStrategies.SaveDocument(previous);

        var trading = new MultiBrokerRuntimeWithoutKernel();
        var liveService = new ChartStrategyLiveService(
            trading,
            strategyCatalog,
            catalog,
            chartStrategies,
            Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json"),
            Path.Combine(repoRoot, "docs", "config", "taifex-holidays-2026.json"));

        var enableEntry = ChartStrategyService.CreateDefaultEntry("TX");
        enableEntry.Id = entry.Id;
        enableEntry.AccountId = "paper";
        enableEntry.LiveTradingEnabled = true;
        var incoming = new ChartStrategyListDocument
        {
            SelectedEntryId = enableEntry.Id,
            Entries = [enableEntry],
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            liveService.ApplyPutAsync(previous, incoming, CancellationToken.None));
        var reloaded = chartStrategies.LoadDocument();
        Assert.False(reloaded.Entries[0].LiveTradingEnabled);
    }

    private static ChartStrategyLiveService CreateLiveService(ITradingApplicationService trading)
    {
        var repoRoot = FindRepoRoot();
        var layoutRoot = Path.Combine(Path.GetTempPath(), $"owl-live-val-{Guid.NewGuid():N}");
        var layout = new DesktopConfigLayout(layoutRoot, repoRoot);
        var settings = new DesktopSettingsService(layout);
        var catalog = new QuantTrading.DataCatalog.ParquetDataCatalog(
            CatalogImportApplicationService.LoadCatalogOptions(layout.CatalogPath, repoRoot));
        var strategyCatalog = new StrategyCatalog();
        var chartStrategies = new ChartStrategyService(settings, repoRoot, catalog, strategyCatalog);
        return new ChartStrategyLiveService(
            trading,
            strategyCatalog,
            catalog,
            chartStrategies,
            Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json"),
            Path.Combine(repoRoot, "docs", "config", "taifex-holidays-2026.json"));
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "QuantTrading.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException();
    }

    /// <summary>Passes live-enable validation but fails runner start (no kernel).</summary>
    private sealed class MultiBrokerRuntimeWithoutKernel : ITradingApplicationService
    {
        public bool IsRuntimeActive => true;

        public bool IsMultiBrokerLiveRuntimeActive => true;

        public ITradingKernel? TryGetActiveKernel() => null;

        public Task StartSimulationAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StartLiveAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StartMultiBrokerDemoAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StartMultiBrokerAsync(MultiBrokerApplicationPaths paths, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task StartFubonNeoLiveAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<bool> ReconcileBrokerPositionsAsync(AccountId accountId, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task<BrokerMarginSnapshot?> GetBrokerMarginSnapshotAsync(
            AccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult<BrokerMarginSnapshot?>(null);

        public Task SubscribeMarketDataAsync(
            AccountId accountId,
            InstrumentId instrumentId,
            MarketDataType dataType,
            CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task UnsubscribeMarketDataAsync(
            AccountId accountId,
            InstrumentId instrumentId,
            MarketDataType dataType,
            CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public IDisposable AddOrderEventListener(Action<OrderEvent> listener) => NoOpDisposable.Instance;

        public MarketDataPoolHealthSnapshot? TryGetMarketDataPoolHealth() => null;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        private sealed class NoOpDisposable : IDisposable
        {
            public static NoOpDisposable Instance { get; } = new();

            public void Dispose()
            {
            }
        }

        public Task<ManualTradingResult> SubmitManualOrderAsync(OrderRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(ManualTradingResult.Reject("NO_KERNEL", "no kernel"));

        public Task<ManualTradingResult> CancelManualOrderAsync(
            OrderId orderId,
            AccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult(ManualTradingResult.Accept(orderId.Value));

        public Task<ManualTradingResult> ModifyManualOrderAsync(
            OrderId orderId,
            AccountId accountId,
            OrderModification modification,
            CancellationToken cancellationToken) =>
            Task.FromResult(ManualTradingResult.Accept(orderId.Value));

        public Task<BrokerTradingSyncResult> SyncBrokerTradingStateAsync(
            AccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult(new BrokerTradingSyncResult(true));

        public IReadOnlyList<Fill> GetRecordedFills(AccountId accountId) => [];

        public IReadOnlyList<TradingAccountBinding> GetTradingAccounts() => [];

        public IReadOnlyList<Position> GetPositions(AccountId accountId) => [];

        public AccountSnapshot? GetAccountSnapshot(AccountId accountId) => null;

        public IReadOnlyList<Order> GetOpenOrders(AccountId accountId) => [];

        public IReadOnlyList<Order> GetOrdersWithFills(AccountId accountId) => [];

        public Task<IReadOnlyList<BrokerWorkingOrderSnapshot>> QueryBrokerWorkingOrdersAsync(
            AccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BrokerWorkingOrderSnapshot>>([]);

        public Task<IReadOnlyList<Fill>> QueryBrokerRecentFillsAsync(
            AccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Fill>>([]);
    }
}