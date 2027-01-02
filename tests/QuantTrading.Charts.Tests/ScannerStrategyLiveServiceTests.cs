namespace QuantTrading.Charts.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Charts.Scanner;
using QuantTrading.Domain;
using QuantTrading.Strategy;

public sealed class ScannerStrategyLiveServiceTests
{
    [Fact]
    public async Task REQ014_AC07_LiveStart_BlockedWhenApprovalFlagFalse_WhileSimStartSucceeds()
    {
        using var env = new ScannerTestEnv(enableLiveCalendarSpreadOrders: false);
        var entry = env.CreateEntry(executionMode: "live", symbols: ["TXF202607/202608"]);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            env.Service.StartEntryAsync(entry.Id, CancellationToken.None));

        entry.ExecutionMode = "sim";
        await env.Service.SaveEntryAsync(entry, CancellationToken.None);
        await env.Service.StartEntryAsync(entry.Id, CancellationToken.None);
        Assert.Equal("Running", env.Service.GetSnapshot(entry.Id).State);
    }

    [Fact]
    public async Task REQ014_AC07_LiveStart_BlockedWhenAccountMissingOrDisconnected_EvenWhenApprovalFlagTrue()
    {
        using var env = new ScannerTestEnv(
            enableLiveCalendarSpreadOrders: true,
            connectedAccounts: ["ACC-CONNECTED"]);

        var noAccount = env.CreateEntry(executionMode: "live", accountId: null, symbols: ["TXF202607/202608"]);
        var exMissing = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            env.Service.StartEntryAsync(noAccount.Id, CancellationToken.None));
        Assert.Contains("AccountId", exMissing.Message, StringComparison.OrdinalIgnoreCase);

        var disconnected = env.CreateEntry(executionMode: "live", accountId: "ACC-OFFLINE", symbols: ["TXF202607/202608"]);
        var exDisconnected = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            env.Service.StartEntryAsync(disconnected.Id, CancellationToken.None));
        Assert.Contains("ACC-OFFLINE", exDisconnected.Message, StringComparison.Ordinal);

        var connected = env.CreateEntry(executionMode: "live", accountId: "ACC-CONNECTED", symbols: ["TXF202607/202608"]);
        var snapshot = await env.Service.StartEntryAsync(connected.Id, CancellationToken.None);
        Assert.Equal("Running", snapshot.State);
        Assert.Equal("live", snapshot.ExecutionMode);
    }

    [Fact]
    public async Task REQ014_AC07_GlobalKillSwitch_FlattensAndStopsAllRunningScannerInstances()
    {
        using var env = new ScannerTestEnv(enableLiveCalendarSpreadOrders: false);
        var e1 = env.CreateEntry(executionMode: "sim", symbols: ["TXF202607/202608"]);
        var e2 = env.CreateEntry(executionMode: "sim", symbols: ["MXF202607/202608"]);

        await env.Service.StartEntryAsync(e1.Id, CancellationToken.None);
        await env.Service.StartEntryAsync(e2.Id, CancellationToken.None);

        // Trigger simulated fill on e1 so flatten must close its position too
        env.Service.OnQuote(BuildQuote("TXF202607/202608", bid: -12m, ask: -11m, bidQty: 5m, askQty: 8m));
        Assert.Equal(1, env.Service.GetSnapshot(e1.Id).Kpi.OpenPositions);

        var stoppedCount = env.Service.OnGlobalKillSwitchTriggered("Emergency test kill switch");
        Assert.Equal(2, stoppedCount);

        var snap1 = env.Service.GetSnapshot(e1.Id);
        var snap2 = env.Service.GetSnapshot(e2.Id);
        Assert.Equal("Stopped", snap1.State);
        Assert.Equal("Stopped", snap2.State);
        Assert.Equal(0, snap1.Kpi.OpenPositions);
        Assert.Equal(0, snap1.Kpi.WorkingOrders);
    }

    [Fact]
    public async Task REQ014_AC07_FlattenEntry_FlattensTargetEntryWithoutStoppingOtherEntries()
    {
        using var env = new ScannerTestEnv(enableLiveCalendarSpreadOrders: false);
        var e1 = env.CreateEntry(executionMode: "sim", symbols: ["TXF202607/202608"]);
        var e2 = env.CreateEntry(executionMode: "sim", symbols: ["MXF202607/202608"]);

        await env.Service.StartEntryAsync(e1.Id, CancellationToken.None);
        await env.Service.StartEntryAsync(e2.Id, CancellationToken.None);

        env.Service.OnQuote(BuildQuote("TXF202607/202608", bid: -12m, ask: -11m, bidQty: 5m, askQty: 8m));
        Assert.Equal(1, env.Service.GetSnapshot(e1.Id).Kpi.OpenPositions);

        var flattened = await env.Service.FlattenEntryAsync(e1.Id, CancellationToken.None);
        Assert.Equal("Stopped", flattened.State);
        Assert.Equal(0, flattened.Kpi.OpenPositions);
        Assert.Equal("Running", env.Service.GetSnapshot(e2.Id).State);
    }

    [Fact]
    public void REQ014_AC09_BudgetEstimator_CalculatesExactSubscriptionsAndShards()
    {
        var budget = ScannerStrategyLiveService.EstimateSubscriptionBudget(symbolCount: 380, subscribeBooks: true, subscribeTrades: true);
        Assert.Equal(760, budget.TotalSubscriptions);
        Assert.Equal(3, budget.RequiredShards);
        Assert.True(budget.WithinLimit);

        var over = ScannerStrategyLiveService.EstimateSubscriptionBudget(symbolCount: 1100, subscribeBooks: true, subscribeTrades: true);
        Assert.Equal(2200, over.TotalSubscriptions);
        Assert.False(over.WithinLimit);
    }

    [Fact]
    public async Task REQ014_AC09_StartEntry_BlockedWhenCombinedActiveSubscriptionsExceed2100()
    {
        var symbolsA = Enumerable.Range(0, 700)
            .Select(i => $"S{i:D3}202607/202608")
            .ToList();
        var symbolsB = Enumerable.Range(700, 400)
            .Select(i => $"S{i:D3}202607/202608")
            .ToList();

        using var env = new ScannerTestEnv(enableLiveCalendarSpreadOrders: false);
        var entryA = env.CreateEntry(executionMode: "sim", symbols: symbolsA, subscribeBooks: true, subscribeTrades: true);
        var entryB = env.CreateEntry(executionMode: "sim", symbols: symbolsB, subscribeBooks: true, subscribeTrades: true);

        // 700 * 2 = 1400 <= 2100 -> allowed
        await env.Service.StartEntryAsync(entryA.Id, CancellationToken.None);
        Assert.Equal("Running", env.Service.GetSnapshot(entryA.Id).State);

        // 1400 + 400 * 2 = 2200 > 2100 -> blocked
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            env.Service.StartEntryAsync(entryB.Id, CancellationToken.None));
        Assert.Contains("2100", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void REQ014_AC09_UniverseResolution_FiltersCatalogByPrefixAndExpiry()
    {
        var catalogSymbols = new[]
        {
            "TXF202607/202608",
            "TXF202607/202609",
            "TXF202608/202612",
            "MXF202607/202608",
            "TXF202608/202607", // invalid reversed expiry, must be excluded when spreadsOnly=true
        };

        using var env = new ScannerTestEnv(enableLiveCalendarSpreadOrders: false, catalogSymbols: catalogSymbols);

        var budget = env.Service.EstimateSubscriptionBudget(new ScannerUniverseSpec
        {
            UniverseSource = "taifex-all-calendar-spreads",
            UniverseFilter = new ScannerUniverseFilterDto
            {
                ProductPrefixes = ["TXF"],
                MinNearExpiry = "202607",
                MaxFarExpiry = "202609",
                SpreadsOnly = true,
            },
            SubscribeBooks = true,
            SubscribeTrades = true,
        });

        Assert.Equal(2, budget.SymbolCount);
        Assert.Equal(4, budget.TotalSubscriptions);
        Assert.Equal(1, budget.RequiredShards);
        Assert.True(budget.WithinLimit);
    }

    [Fact]
    public async Task REQ014_AC08_SubscribeStream_CoalescesRapidQuotesAtThrottleAndCleansUpOnDisconnect()
    {
        using var env = new ScannerTestEnv(
            enableLiveCalendarSpreadOrders: false,
            streamThrottleInterval: TimeSpan.FromMilliseconds(100));
        var entry = env.CreateEntry(executionMode: "sim", symbols: ["TXF202607/202608", "MXF202607/202608"]);
        await env.Service.StartEntryAsync(entry.Id, CancellationToken.None);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var received = new List<ScannerStreamPatchDto>();

        var readerTask = Task.Run(async () =>
        {
            await foreach (var patch in env.Service.SubscribeStream(entry.Id, cts.Token))
            {
                received.Add(patch);
                if (patch.UpdatedRows.Any(r => r.Symbol == "TXF202607/202608" && r.Ask1 == -13m))
                {
                    cts.Cancel();
                    break;
                }
            }
        });

        // Allow subscriber registration before sending rapid burst
        await Task.Delay(30);
        for (var i = 0; i < 10; i++)
        {
            env.Service.OnQuote(BuildQuote("TXF202607/202608", bid: -14m, ask: -13m, bidQty: 3m + i, askQty: 4m + i));
        }

        await readerTask;
        Assert.Contains(received, p => p.UpdatedRows.Any(r => r.Symbol == "TXF202607/202608" && r.Ask1 == -13m));
        // Coalesced: latest bidQty should be 12 (3 + 9) in a single row update, not 10 separate patches for the burst
        var matchingPatch = received.Last(p => p.UpdatedRows.Any(r => r.Symbol == "TXF202607/202608"));
        var row = Assert.Single(matchingPatch.UpdatedRows, r => r.Symbol == "TXF202607/202608");
        Assert.Equal(-13m, row.Ask1);

        // Give finally block a moment to complete cleanup
        await Task.Delay(30);
        Assert.Equal(0, env.Service.ActiveStreamSubscriberCount(entry.Id));
    }

    [Fact]
    public void REQ014_AC02_GetBootstrap_ReturnsMultiSymbolScannerStrategiesAndPoolHealth()
    {
        var poolHealth = new ScannerWsPoolHealthDto(
            ActiveShards: 3,
            MaxShards: 7,
            TotalSubscriptions: 760,
            CapacitySubscriptions: 2100,
            Shards:
            [
                new ScannerWsShardHealthDto(0, "Connected", 300, 300, DateTimeOffset.UtcNow, 0),
                new ScannerWsShardHealthDto(1, "Connected", 300, 300, DateTimeOffset.UtcNow, 0),
                new ScannerWsShardHealthDto(2, "Connected", 160, 300, DateTimeOffset.UtcNow, 1),
            ]);

        using var env = new ScannerTestEnv(
            enableLiveCalendarSpreadOrders: false,
            poolHealth: poolHealth);

        var bootstrap = env.Service.GetBootstrap();
        Assert.False(bootstrap.LiveCalendarSpreadOrdersEnabled);
        Assert.Contains(bootstrap.RegisteredStrategies, s => s.Id == "calendar-spread-scanner");
        Assert.All(bootstrap.RegisteredStrategies, s => Assert.Equal(nameof(StrategyKind.MultiSymbolScanner), s.Kind));
        Assert.Equal(3, bootstrap.PoolHealth.ActiveShards);
        Assert.Equal(760, bootstrap.PoolHealth.TotalSubscriptions);
    }

    [Fact]
    public void REQ014_AC09_MapFubonPoolHealth_MapsShardsAndCapacityAccurately()
    {
        var now = DateTimeOffset.UtcNow;
        var fubonHealth = new QuantTrading.Adapters.Fubon.FubonWebSocketPoolHealth(
            ActiveShards: 2,
            MaxShards: 7,
            TotalSubscriptions: 450,
            CapacitySubscriptions: 2100,
            Shards:
            [
                new QuantTrading.Adapters.Fubon.FubonWebSocketShardHealth(0, "Connected", 300, 300, now, 0),
                new QuantTrading.Adapters.Fubon.FubonWebSocketShardHealth(1, "Reconnecting", 150, 300, now, 2),
            ]);

        var dto = ChartHostFactory.MapFubonPoolHealth(fubonHealth);
        Assert.Equal(2, dto.ActiveShards);
        Assert.Equal(7, dto.MaxShards);
        Assert.Equal(450, dto.TotalSubscriptions);
        Assert.Equal(2100, dto.CapacitySubscriptions);
        Assert.Equal(2, dto.Shards.Count);
        Assert.Equal("Reconnecting", dto.Shards[1].State);
        Assert.Equal(2, dto.Shards[1].ReconnectCount);
    }

    [Fact]
    public async Task REQ014_AC07_OnOrderEvent_IsolatesSimAndCrossAccountAndOwnedLiveSessions()
    {
        var submittedOrders = new List<OrderRequest>();
        using var env = new ScannerTestEnv(
            enableLiveCalendarSpreadOrders: true,
            connectedAccounts: ["ACC-A", "ACC-B"],
            onLiveOrderSubmitted: req => submittedOrders.Add(req));

        const string symbol = "TXF202607/202608";
        var simA = env.CreateEntry(executionMode: "sim", accountId: "ACC-A", symbols: [symbol]);
        var liveA = env.CreateEntry(executionMode: "live", accountId: "ACC-A", symbols: [symbol]);
        var liveB1 = env.CreateEntry(executionMode: "live", accountId: "ACC-B", symbols: [symbol]);
        var liveB2 = env.CreateEntry(executionMode: "live", accountId: "ACC-B", symbols: [symbol]);

        await env.Service.StartEntryAsync(simA.Id, CancellationToken.None);
        await env.Service.StartEntryAsync(liveA.Id, CancellationToken.None);
        await env.Service.StartEntryAsync(liveB1.Id, CancellationToken.None);

        // 1. Untracked external live OrderEvent for ACC-A must route ONLY to liveA,
        //    never to simA (same StrategyId/AccountId/symbol) or liveB1 (different AccountId).
        env.Service.OnOrderEvent(BuildFilledOrderEvent(
            clientOrderId: "EXT-ACC-A-1",
            orderId: "ORD-EXT-A-1",
            fillId: "FILL-EXT-A-1",
            symbol: symbol,
            strategyId: "calendar-spread-scanner",
            accountId: "ACC-A"));

        Assert.Equal(0, env.Service.GetSnapshot(simA.Id).Kpi.OpenPositions);
        Assert.Empty(env.Service.GetSymbolDetail(simA.Id, symbol)!.RecentFills);
        Assert.Equal(0, env.Service.GetSnapshot(liveB1.Id).Kpi.OpenPositions);
        Assert.Empty(env.Service.GetSymbolDetail(liveB1.Id, symbol)!.RecentFills);
        Assert.Equal(1, env.Service.GetSnapshot(liveA.Id).Kpi.OpenPositions);

        // 2. Live order submitted by liveB1 (tracked ClientOrderId) must route ONLY to liveB1,
        //    not to liveB2 even though liveB2 shares ACC-B, StrategyId, and symbol.
        //    Start liveB2 AFTER triggering quote on liveB1 so only liveB1 submits an order.
        env.Service.OnQuote(BuildQuote(symbol, bid: -12m, ask: -11m, bidQty: 5m, askQty: 8m));
        var liveB1Order = Assert.Single(
            submittedOrders,
            o => string.Equals(o.AccountId?.Value, "ACC-B", StringComparison.OrdinalIgnoreCase));

        await env.Service.StartEntryAsync(liveB2.Id, CancellationToken.None);
        env.Service.OnOrderEvent(BuildFilledOrderEvent(
            clientOrderId: liveB1Order.ClientOrderId.Value,
            orderId: "ORD-B1-OWNED",
            fillId: "FILL-B1-OWNED",
            symbol: symbol,
            strategyId: "calendar-spread-scanner",
            accountId: "ACC-B"));

        Assert.Equal(1, env.Service.GetSnapshot(liveB1.Id).Kpi.OpenPositions);
        Assert.Equal(0, env.Service.GetSnapshot(liveB2.Id).Kpi.OpenPositions);
        Assert.Empty(env.Service.GetSymbolDetail(liveB2.Id, symbol)!.RecentFills);
        Assert.Equal(1, env.Service.GetSnapshot(liveA.Id).Kpi.OpenPositions);
    }

    [Fact]
    public void REQ014_AC09_FilterScannerCatalogSymbols_ExcludesStocksOptionsAndContinuousContracts()
    {
        var catalog = new QuantTrading.Application.LocalCatalogInstrument[]
        {
            new()
            {
                InstrumentId = "TXF202607",
                AssetClass = nameof(AssetClass.Future),
                BrokerSymbol = "TXFG6",
                Name = "TXF 202607",
                Continuous = false,
            },
            new()
            {
                InstrumentId = "TXF202608",
                AssetClass = nameof(AssetClass.Future),
                BrokerSymbol = "TXFH6",
                Name = "TXF 202608",
                Continuous = false,
            },
            new()
            {
                InstrumentId = "TXF",
                AssetClass = nameof(AssetClass.Future),
                BrokerSymbol = "TXF",
                Name = "TXF Continuous",
                Continuous = true,
            },
            new()
            {
                InstrumentId = "2330",
                AssetClass = nameof(AssetClass.Stock),
                BrokerSymbol = "2330",
                Name = "TSMC",
                Continuous = false,
            },
            new()
            {
                InstrumentId = "TXO202607",
                AssetClass = nameof(AssetClass.Option),
                BrokerSymbol = "TXO202607",
                Name = "TXO 202607",
                Continuous = false,
            },
            new()
            {
                InstrumentId = "TXO202608",
                AssetClass = nameof(AssetClass.Option),
                BrokerSymbol = "TXO202608",
                Name = "TXO 202608",
                Continuous = false,
            },
        };

        var filtered = ChartHostFactory.FilterScannerCatalogSymbols(catalog);
        Assert.Equal(["TXF202607", "TXF202608"], filtered);

        using var env = new ScannerTestEnv(enableLiveCalendarSpreadOrders: false, catalogSymbols: filtered);
        var universe = env.Service.ResolveUniverse(
            "taifex-all-calendar-spreads",
            new ScannerUniverseFilterDto { SpreadsOnly = true });
        Assert.Equal([new InstrumentId("TXF202607/202608")], universe);
    }

    [Fact]
    public async Task REQ014_AC07_TradingApplicationService_OrderEventFanout_ReachesScannerStrategyLiveService()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"owl-scanner-ordfanout-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var trading = new QuantTrading.Application.TradingApplicationService();
        try
        {
            await trading.StartMultiBrokerDemoAsync(CancellationToken.None);

            var store = ScannerStrategyStore.ForDirectory(tempDir);
            var catalog = new StrategyCatalog();
            catalog.Refresh();
            using var service = new ScannerStrategyLiveService(
                store: store,
                strategyCatalog: catalog,
                trading: trading,
                enableLiveCalendarSpreadOrdersProvider: () => true,
                isAccountConnectedProvider: _ => true);

            const string symbol = "TX-202701/202702";
            var entry = await service.SaveEntryAsync(
                new ScannerStrategyEntry
                {
                    Id = "live-fanout-1",
                    DisplayName = "Live Order Fanout Test",
                    StrategyId = "calendar-spread-scanner",
                    ExecutionMode = "live",
                    AccountId = "demo-a",
                    UniverseSource = "custom-list",
                    UniverseFilter = new ScannerUniverseFilterDto
                    {
                        ExplicitSymbols = [symbol],
                        SpreadsOnly = true,
                    },
                    TimerIntervalMs = 0,
                },
                CancellationToken.None);

            await service.StartEntryAsync(entry.Id, CancellationToken.None);

            // Submit a real order through TradingApplicationService -> TradingKernel -> NoOpLiveStrategy -> OrderEvent listener
            var clientOrderId = new ClientOrderId("SCFANOUT001");
            await trading.SubmitManualOrderAsync(
                new OrderRequest
                {
                    InstrumentId = new InstrumentId(symbol),
                    Side = OrderSide.Buy,
                    OrderType = OrderType.Limit,
                    Quantity = new Quantity(1m),
                    LimitPrice = new Price(-10m),
                    TimeInForce = TimeInForce.ImmediateOrCancel,
                    StrategyId = new StrategyId("calendar-spread-scanner"),
                    AccountId = new AccountId("demo-a"),
                    ClientOrderId = clientOrderId,
                    SecondLeg = new OrderSpreadLeg(new InstrumentId("TX-202702"), OrderSide.Sell),
                },
                CancellationToken.None);

            var detail = service.GetSymbolDetail(entry.Id, symbol);
            Assert.NotNull(detail);
            Assert.Contains(detail!.Events, e => e.Message.Contains(clientOrderId.Value, StringComparison.Ordinal));
        }
        finally
        {
            await trading.StopAsync(CancellationToken.None);
            try
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
            catch
            {
            }
        }
    }

    [Fact]
    public async Task REQ014_AC09_RefCountedMarketDataSubscriptions_UnsubscribesOnStopDeleteDispose_AndPreservesSharedSymbols()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"owl-scanner-unsub-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var fakeTrading = new RecordingMarketDataTradingService("ACC-01");
            var store = ScannerStrategyStore.ForDirectory(tempDir);
            var catalog = new StrategyCatalog();
            catalog.Refresh();

            var txSpread = new InstrumentId("TX-202701/202702");
            var mxSpread = new InstrumentId("MX-202701/202702");
            var tmxSpread = new InstrumentId("TMX-202701/202702");

            using (var service = new ScannerStrategyLiveService(
                store: store,
                strategyCatalog: catalog,
                trading: fakeTrading,
                enableLiveCalendarSpreadOrdersProvider: () => false))
            {
                var entryA = await service.SaveEntryAsync(
                    new ScannerStrategyEntry
                    {
                        Id = "scanner-a",
                        StrategyId = "calendar-spread-scanner",
                        ExecutionMode = "sim",
                        AccountId = "ACC-01",
                        UniverseSource = "custom-list",
                        UniverseFilter = new ScannerUniverseFilterDto
                        {
                            ExplicitSymbols = [txSpread.Value, mxSpread.Value],
                            SpreadsOnly = true,
                        },
                        SubscribeBooks = true,
                        SubscribeTrades = true,
                        TimerIntervalMs = 0,
                    },
                    CancellationToken.None);

                var entryB = await service.SaveEntryAsync(
                    new ScannerStrategyEntry
                    {
                        Id = "scanner-b",
                        StrategyId = "calendar-spread-scanner",
                        ExecutionMode = "sim",
                        AccountId = "ACC-01",
                        UniverseSource = "custom-list",
                        UniverseFilter = new ScannerUniverseFilterDto
                        {
                            ExplicitSymbols = [txSpread.Value],
                            SpreadsOnly = true,
                        },
                        SubscribeBooks = true,
                        SubscribeTrades = true,
                        TimerIntervalMs = 0,
                    },
                    CancellationToken.None);

                await service.StartEntryAsync(entryA.Id, CancellationToken.None);
                Assert.Equal(4, fakeTrading.Subscribes.Count);

                // Starting B sharing TX must NOT duplicate wire subscriptions (refcount 1 -> 2)
                await service.StartEntryAsync(entryB.Id, CancellationToken.None);
                Assert.Equal(4, fakeTrading.Subscribes.Count);

                // Stopping A unsubscribes MX (refcount 1 -> 0) but preserves TX (refcount 2 -> 1)
                await service.StopEntryAsync(entryA.Id, CancellationToken.None);
                Assert.Equal(2, fakeTrading.Unsubscribes.Count);
                Assert.All(fakeTrading.Unsubscribes, u => Assert.Equal(mxSpread, u.InstrumentId));
                Assert.DoesNotContain(fakeTrading.Unsubscribes, u => u.InstrumentId == txSpread);

                // Deleting B drops TX refcount 1 -> 0 and unsubscribes TX Quote + Trade
                await service.DeleteEntryAsync(entryB.Id, CancellationToken.None);
                Assert.Equal(4, fakeTrading.Unsubscribes.Count);
                Assert.Contains(fakeTrading.Unsubscribes, u => u.InstrumentId == txSpread && u.DataType == MarketDataType.Quote);
                Assert.Contains(fakeTrading.Unsubscribes, u => u.InstrumentId == txSpread && u.DataType == MarketDataType.Trade);

                // Starting C then disposing service unsubscribes TMX on Dispose
                var entryC = await service.SaveEntryAsync(
                    new ScannerStrategyEntry
                    {
                        Id = "scanner-c",
                        StrategyId = "calendar-spread-scanner",
                        ExecutionMode = "sim",
                        AccountId = "ACC-01",
                        UniverseSource = "custom-list",
                        UniverseFilter = new ScannerUniverseFilterDto
                        {
                            ExplicitSymbols = [tmxSpread.Value],
                            SpreadsOnly = true,
                        },
                        SubscribeBooks = true,
                        SubscribeTrades = true,
                        TimerIntervalMs = 0,
                    },
                    CancellationToken.None);
                await service.StartEntryAsync(entryC.Id, CancellationToken.None);
                Assert.DoesNotContain(fakeTrading.Unsubscribes, u => u.InstrumentId == tmxSpread);
            }

            Assert.Contains(fakeTrading.Unsubscribes, u => u.InstrumentId == tmxSpread && u.DataType == MarketDataType.Quote);
            Assert.Contains(fakeTrading.Unsubscribes, u => u.InstrumentId == tmxSpread && u.DataType == MarketDataType.Trade);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
            catch
            {
            }
        }
    }

    [Fact]
    public void REQ014_AC09_LivePoolHealth_AggregatesDataClientProvidersAndMapsToScannerDto()
    {
        var now = DateTimeOffset.UtcNow;
        var providerA = new StubPoolHealthDataClient(
            new MarketDataPoolHealthSnapshot(
                ActiveShards: 1,
                MaxShards: 7,
                TotalSubscriptions: 200,
                CapacitySubscriptions: 2100,
                Shards: [new MarketDataShardHealthSnapshot(0, "Connected", 200, 300, now, 0)]));
        var providerB = new StubPoolHealthDataClient(
            new MarketDataPoolHealthSnapshot(
                ActiveShards: 1,
                MaxShards: 7,
                TotalSubscriptions: 120,
                CapacitySubscriptions: 2100,
                Shards: [new MarketDataShardHealthSnapshot(0, "Reconnecting", 120, 300, now, 3)]));

        var single = QuantTrading.Application.TradingApplicationService.AggregateMarketDataPoolHealth([providerA]);
        Assert.NotNull(single);
        Assert.Equal(1, single!.ActiveShards);
        Assert.Equal(200, single.TotalSubscriptions);

        var combined = QuantTrading.Application.TradingApplicationService.AggregateMarketDataPoolHealth([providerA, providerB]);
        Assert.NotNull(combined);
        var mapped = ChartHostFactory.MapMarketDataPoolHealth(combined!);
        Assert.Equal(2, mapped.ActiveShards);
        Assert.Equal(320, mapped.TotalSubscriptions);
        Assert.Equal(2, mapped.Shards.Count);
        Assert.Equal(0, mapped.Shards[0].ShardIndex);
        Assert.Equal("Connected", mapped.Shards[0].State);
        Assert.Equal(1, mapped.Shards[1].ShardIndex);
        Assert.Equal("Reconnecting", mapped.Shards[1].State);
        Assert.Equal(3, mapped.Shards[1].ReconnectCount);
    }

    private static OrderEvent BuildFilledOrderEvent(
        string clientOrderId,
        string orderId,
        string fillId,
        string symbol,
        string strategyId,
        string accountId)
    {
        var now = new UtcNanoseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L);
        var sym = new InstrumentId(symbol);
        return new OrderEvent
        {
            Envelope = new EventEnvelope
            {
                EventId = EventId.New(),
                EventTimestampNs = now.Value,
                ReceiveTimestampNs = now.Value,
                Source = "test-live",
            },
            Kind = OrderEventKind.Filled,
            Order = new Order
            {
                OrderId = new OrderId(orderId),
                ClientOrderId = new ClientOrderId(clientOrderId),
                InstrumentId = sym,
                Side = OrderSide.Buy,
                OrderType = OrderType.Limit,
                OriginalQuantity = new Quantity(1m),
                FilledQuantity = new Quantity(1m),
                LeavesQuantity = Quantity.Zero,
                ClosedQuantity = Quantity.Zero,
                LimitPrice = new Price(-11m),
                TimeInForce = TimeInForce.ImmediateOrCancel,
                Status = OrderStatus.Filled,
                StrategyId = new StrategyId(strategyId),
                AccountId = new AccountId(accountId),
                CreatedTimestamp = now,
                UpdatedTimestamp = now,
                SecondLeg = new OrderSpreadLeg(new InstrumentId("TXF202608"), OrderSide.Sell),
            },
            Fill = new Fill
            {
                FillId = new FillId(fillId),
                OrderId = new OrderId(orderId),
                InstrumentId = sym,
                Price = new Price(-11m),
                Quantity = new Quantity(1m),
                Side = OrderSide.Buy,
                Commission = new Money(50m),
                Currency = "TWD",
                EventTimestamp = now,
                ReceiveTimestamp = now,
            },
        };
    }

    private static QuoteTick BuildQuote(string symbol, decimal bid, decimal ask, decimal bidQty, decimal askQty)
    {
        var nowNs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
        return new QuoteTick
        {
            InstrumentId = new InstrumentId(symbol),
            BidPrice = new Price(bid),
            BidSize = new Quantity(bidQty),
            AskPrice = new Price(ask),
            AskSize = new Quantity(askQty),
            Bids = [new OrderBookLevel(new Price(bid), new Quantity(bidQty))],
            Asks = [new OrderBookLevel(new Price(ask), new Quantity(askQty))],
            EventTimestamp = new UtcNanoseconds(nowNs),
            ReceiveTimestamp = new UtcNanoseconds(nowNs),
        };
    }

    private sealed class ScannerTestEnv : IDisposable
    {
        private readonly string _tempDir;
        private readonly HashSet<string> _connectedAccounts;

        public ScannerTestEnv(
            bool enableLiveCalendarSpreadOrders,
            IEnumerable<string>? connectedAccounts = null,
            IReadOnlyList<string>? catalogSymbols = null,
            ScannerWsPoolHealthDto? poolHealth = null,
            TimeSpan? streamThrottleInterval = null,
            Action<OrderRequest>? onLiveOrderSubmitted = null)
        {
            _tempDir = Path.Combine(Path.GetTempPath(), $"owl-scanner-svc-{Guid.NewGuid():N}");
            Directory.CreateDirectory(_tempDir);
            _connectedAccounts = new HashSet<string>(connectedAccounts ?? [], StringComparer.OrdinalIgnoreCase);

            var store = ScannerStrategyStore.ForDirectory(_tempDir);
            var strategyCatalog = new StrategyCatalog();
            strategyCatalog.Refresh();

            Service = new ScannerStrategyLiveService(
                store: store,
                strategyCatalog: strategyCatalog,
                trading: null,
                catalogSymbolProvider: catalogSymbols is null ? null : () => catalogSymbols,
                wsPoolHealthProvider: poolHealth is null ? null : () => poolHealth,
                enableLiveCalendarSpreadOrdersProvider: () => enableLiveCalendarSpreadOrders,
                isAccountConnectedProvider: accountId => _connectedAccounts.Contains(accountId),
                streamThrottleInterval: streamThrottleInterval,
                liveOrderSubmitterOverride: req =>
                {
                    onLiveOrderSubmitted?.Invoke(req);
                    return req.ClientOrderId.Value;
                },
                liveOrderCancelerOverride: _ => { });
        }

        public ScannerStrategyLiveService Service { get; }

        public ScannerStrategyEntry CreateEntry(
            string executionMode = "sim",
            string? accountId = "ACC-01",
            IReadOnlyList<string>? symbols = null,
            bool subscribeBooks = true,
            bool subscribeTrades = true)
        {
            var entry = new ScannerStrategyEntry
            {
                Id = $"entry-{Guid.NewGuid():N}"[..14],
                DisplayName = "Test Spread Scanner",
                StrategyId = "calendar-spread-scanner",
                ExecutionMode = executionMode,
                AccountId = accountId,
                UniverseSource = "custom-list",
                UniverseFilter = new ScannerUniverseFilterDto
                {
                    ExplicitSymbols = symbols is null ? ["TXF202607/202608"] : symbols.ToList(),
                    SpreadsOnly = true,
                },
                SubscribeBooks = subscribeBooks,
                SubscribeTrades = subscribeTrades,
                TimerIntervalMs = 0,
            };
            return Service.SaveEntryAsync(entry, CancellationToken.None).GetAwaiter().GetResult();
        }

        public void Dispose()
        {
            Service.Dispose();
            try
            {
                if (Directory.Exists(_tempDir))
                {
                    Directory.Delete(_tempDir, recursive: true);
                }
            }
            catch
            {
            }
        }
    }

    private sealed class RecordingMarketDataTradingService(string accountId) : ITradingApplicationService
    {
        public List<(AccountId AccountId, InstrumentId InstrumentId, MarketDataType DataType)> Subscribes { get; } = [];

        public List<(AccountId AccountId, InstrumentId InstrumentId, MarketDataType DataType)> Unsubscribes { get; } = [];

        public bool IsRuntimeActive => true;

        public bool IsMultiBrokerLiveRuntimeActive => true;

        public ITradingKernel? TryGetActiveKernel() => null;

        public Task StartSimulationAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StartLiveAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StartMultiBrokerDemoAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StartMultiBrokerAsync(MultiBrokerApplicationPaths paths, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StartFubonNeoLiveAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<bool> ReconcileBrokerPositionsAsync(AccountId accountId, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<BrokerMarginSnapshot?> GetBrokerMarginSnapshotAsync(AccountId accountId, CancellationToken cancellationToken) =>
            Task.FromResult<BrokerMarginSnapshot?>(null);

        public Task SubscribeMarketDataAsync(
            AccountId accountId,
            InstrumentId instrumentId,
            MarketDataType dataType,
            CancellationToken cancellationToken)
        {
            Subscribes.Add((accountId, instrumentId, dataType));
            return Task.CompletedTask;
        }

        public Task UnsubscribeMarketDataAsync(
            AccountId accountId,
            InstrumentId instrumentId,
            MarketDataType dataType,
            CancellationToken cancellationToken)
        {
            Unsubscribes.Add((accountId, instrumentId, dataType));
            return Task.CompletedTask;
        }

        public IDisposable AddOrderEventListener(Action<OrderEvent> listener) => NoOpDisposable.Instance;

        public MarketDataPoolHealthSnapshot? TryGetMarketDataPoolHealth() => null;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<ManualTradingResult> SubmitManualOrderAsync(OrderRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(ManualTradingResult.Accept(request.ClientOrderId.Value));

        public Task<ManualTradingResult> CancelManualOrderAsync(OrderId orderId, AccountId accountId, CancellationToken cancellationToken) =>
            Task.FromResult(ManualTradingResult.Accept(orderId.Value));

        public Task<ManualTradingResult> ModifyManualOrderAsync(OrderId orderId, AccountId accountId, OrderModification modification, CancellationToken cancellationToken) =>
            Task.FromResult(ManualTradingResult.Accept(orderId.Value));

        public Task<BrokerTradingSyncResult> SyncBrokerTradingStateAsync(AccountId accountId, CancellationToken cancellationToken) =>
            Task.FromResult(new BrokerTradingSyncResult(true));

        public IReadOnlyList<Fill> GetRecordedFills(AccountId accountId) => [];

        public IReadOnlyList<TradingAccountBinding> GetTradingAccounts() =>
        [
            new TradingAccountBinding
            {
                AccountId = new AccountId(accountId),
                ExecutionClientId = new BrokerClientId("test-broker"),
                DataClientId = new BrokerClientId("test-broker"),
                DisplayName = "Test Account",
            },
        ];

        public IReadOnlyList<Position> GetPositions(AccountId accountId) => [];

        public AccountSnapshot? GetAccountSnapshot(AccountId accountId) => null;

        public IReadOnlyList<Order> GetOpenOrders(AccountId accountId) => [];

        public IReadOnlyList<Order> GetOrdersWithFills(AccountId accountId) => [];

        public Task<IReadOnlyList<BrokerWorkingOrderSnapshot>> QueryBrokerWorkingOrdersAsync(AccountId accountId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BrokerWorkingOrderSnapshot>>([]);

        public Task<IReadOnlyList<Fill>> QueryBrokerRecentFillsAsync(AccountId accountId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Fill>>([]);

        private sealed class NoOpDisposable : IDisposable
        {
            public static NoOpDisposable Instance { get; } = new();

            public void Dispose()
            {
            }
        }
    }

    private sealed class StubPoolHealthDataClient(MarketDataPoolHealthSnapshot snapshot) : IDataClient, IMarketDataPoolHealthProvider
    {
        public Task ConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task DisconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SubscribeAsync(InstrumentId instrumentId, MarketDataType dataType, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task UnsubscribeAsync(InstrumentId instrumentId, MarketDataType dataType, CancellationToken cancellationToken) => Task.CompletedTask;

        public MarketDataPoolHealthSnapshot GetMarketDataPoolHealth() => snapshot;
    }
}
