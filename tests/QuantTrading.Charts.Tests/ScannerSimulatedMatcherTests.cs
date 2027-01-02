namespace QuantTrading.Charts.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Abstractions.RuntimeLogging;
using QuantTrading.Charts.Logging;
using QuantTrading.Charts.Scanner;
using QuantTrading.Domain;
using QuantTrading.Strategy;
using QuantTrading.Strategy.BuiltIn;

public sealed class ScannerSimulatedMatcherTests
{
    [Fact]
    public void REQ014_AC05_SimulatedMatcher_FillsIocAndRestingRod_AtNegativeSpreadPrices_WithDecimalPnL()
    {
        var matcher = new ScannerSimulatedMatcher(pointValueTwd: 200m, feePerLotTwd: 50m);
        var sym = new InstrumentId("TXF202607/202608");
        matcher.OnQuote(MakeQuote(sym, bid: -12m, ask: -11m));

        // Buy IOC at -11 fills immediately against Ask=-11
        var buyEvt = matcher.SubmitOrder(MakeSpreadOrder(sym, OrderSide.Buy, -11m, 1, TimeInForce.ImmediateOrCancel, "C1"), Now(1));
        Assert.Equal(OrderStatus.Filled, buyEvt.Order.Status);
        OrderQuantityInvariant.Validate(buyEvt.Order);
        Assert.Equal(1, matcher.GetPosition(sym).NetQuantity);
        Assert.Equal(-11m, matcher.GetPosition(sym).AvgEntryPrice);

        // Sell ROD at -9 rests until Bid reaches -9
        var sellEvt = matcher.SubmitOrder(MakeSpreadOrder(sym, OrderSide.Sell, -9m, 1, TimeInForce.Day, "C2"), Now(2));
        Assert.Equal(OrderStatus.Accepted, sellEvt.Order.Status);
        OrderQuantityInvariant.Validate(sellEvt.Order);
        var fillEvts = matcher.OnQuote(MakeQuote(sym, bid: -9m, ask: -8m));
        var filled = Assert.Single(fillEvts, e => e.Order.Status == OrderStatus.Filled);
        OrderQuantityInvariant.Validate(filled.Order);

        var pos = matcher.GetPosition(sym);
        Assert.Equal(0, pos.NetQuantity);
        // (+2 points × 200) - (2 × 50 fee) = +300m
        Assert.Equal(300m, pos.RealizedPnL);
    }

    [Fact]
    public void REQ014_AC05_SimulatedMatcher_CancelsUnfilledIoc_AndComputesZeroAndShortDecimalPnL()
    {
        var matcher = new ScannerSimulatedMatcher(pointValueTwd: 200m, feePerLotTwd: 50m);
        var sym = new InstrumentId("TXF202607/202608");
        matcher.OnQuote(MakeQuote(sym, bid: 0m, ask: 1m));

        // Unfilled Buy IOC at -1m cancels immediately
        var unfilled = matcher.SubmitOrder(MakeSpreadOrder(sym, OrderSide.Buy, -1m, 1, TimeInForce.ImmediateOrCancel, "IOC1"), Now(1));
        Assert.Equal(OrderStatus.Canceled, unfilled.Order.Status);
        Assert.Equal(OrderEventKind.Canceled, unfilled.Kind);
        OrderQuantityInvariant.Validate(unfilled.Order);
        Assert.Empty(matcher.GetWorkingOrders(sym));

        // Sell IOC at 0m fills against Bid=0m -> Short 2 at 0m
        var shortOpen = matcher.SubmitOrder(MakeSpreadOrder(sym, OrderSide.Sell, 0m, 2, TimeInForce.ImmediateOrCancel, "S1"), Now(2));
        Assert.Equal(OrderStatus.Filled, shortOpen.Order.Status);
        Assert.Equal(-2, matcher.GetPosition(sym).NetQuantity);
        Assert.Equal(0m, matcher.GetPosition(sym).AvgEntryPrice);

        // Cover via Buy ROD at -3m when Ask drops to -3m -> +3 pts × 2 lots × 200 - (4 × 50 fee) = +1000m
        var cover = matcher.SubmitOrder(MakeSpreadOrder(sym, OrderSide.Buy, -3m, 2, TimeInForce.Day, "B1"), Now(3));
        Assert.Equal(OrderStatus.Accepted, cover.Order.Status);
        var fills = matcher.OnQuote(MakeQuote(sym, bid: -4m, ask: -3m));
        Assert.Single(fills, e => e.Order.Status == OrderStatus.Filled);

        var pos = matcher.GetPosition(sym);
        Assert.Equal(0, pos.NetQuantity);
        Assert.Equal(1000m, pos.RealizedPnL);
        Assert.Equal(0m, pos.UnrealizedPnL);
    }

    [Fact]
    public void REQ014_AC05_SimulatedMatcher_CancelOrderAndCancelAll_RemovesWorkingOrders()
    {
        var matcher = new ScannerSimulatedMatcher(pointValueTwd: 200m, feePerLotTwd: 50m);
        var sym = new InstrumentId("TXF202607/202608");
        matcher.OnQuote(MakeQuote(sym, bid: -12m, ask: -11m));

        matcher.SubmitOrder(MakeSpreadOrder(sym, OrderSide.Buy, -15m, 1, TimeInForce.Day, "R1"), Now(1));
        matcher.SubmitOrder(MakeSpreadOrder(sym, OrderSide.Sell, -8m, 1, TimeInForce.Day, "R2"), Now(2));
        Assert.Equal(2, matcher.GetWorkingOrders(sym).Count);

        var canceledOne = matcher.CancelOrder("R1", Now(3));
        Assert.NotNull(canceledOne);
        Assert.Equal(OrderStatus.Canceled, canceledOne!.Order.Status);
        OrderQuantityInvariant.Validate(canceledOne.Order);
        Assert.Single(matcher.GetWorkingOrders(sym));

        var canceledRest = matcher.CancelAll(Now(4));
        Assert.Single(canceledRest);
        Assert.Empty(matcher.GetWorkingOrders(sym));
    }

    [Fact]
    public void REQ014_AC06_Runner_IsolatesThrowingStrategyCallback_WithoutCrashingHost()
    {
        var logSink = new RuntimeLogStore();
        using var runner = CreateRunnerWith(new ThrowingOnQuoteScannerStrategy(), logSink: logSink);
        var sym = new InstrumentId("TXF202607/202608");
        runner.Start([sym]);
        runner.OnQuote(MakeQuote(sym, -12m, -11m));

        var snap = runner.CaptureSnapshot();
        Assert.Equal("Faulted", snap.State);
        Assert.Contains("boom", snap.LastError ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, snap.Kpi.WorkingOrders);

        var logs = logSink.Query(new RuntimeLogQueryOptions { Category = RuntimeLogCategory.Strategy, MinLevel = RuntimeLogLevel.Error });
        Assert.Contains(logs, l => l.Message.Contains("boom", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void REQ014_AC07_Runner_FlattenCancelsWorkingOrdersAndBlocksFurtherSubmissions()
    {
        var strategy = new RestingBidAndLongPositionScannerStrategy();
        using var runner = CreateRunnerWith(strategy);
        var sym = new InstrumentId("TXF202607/202608");
        runner.Start([sym]);

        // First quote fills a 1-lot long IOC and places a resting ROD bid
        runner.OnQuote(MakeQuote(sym, -12m, -11m));
        var before = runner.CaptureSnapshot();
        Assert.Equal(1, before.Kpi.WorkingOrders);
        Assert.Equal(1, before.Kpi.TotalOpenLots);

        runner.TriggerFlatten();
        var after = runner.CaptureSnapshot();
        Assert.Equal(0, after.Kpi.WorkingOrders);
        Assert.Equal(0, after.Kpi.TotalOpenLots);
        Assert.Equal("Stopped", after.State);

        // Further quotes and direct submissions after flatten must be blocked
        runner.OnQuote(MakeQuote(sym, -12m, -11m));
        strategy.TryForceSubmitAfterFlatten(sym);
        Assert.Equal(0, runner.CaptureSnapshot().Kpi.WorkingOrders);
        Assert.Equal(0, runner.CaptureSnapshot().Kpi.TotalOpenLots);
    }

    [Fact]
    public void REQ014_AC07_Runner_LiveModeFlatten_CancelsWorkingOrdersAndEmitsFlatteningOrder()
    {
        var submitted = new List<OrderRequest>();
        var canceled = new List<string>();
        var sym = new InstrumentId("TXF202607/202608");
        var entry = new ScannerStrategyEntry
        {
            Id = "live-entry",
            StrategyId = "test-live",
            ExecutionMode = "live",
            AccountId = "ACC-1",
            PointValueTwd = 200m,
            FeePerLotTwd = 50m,
        };
        var strategy = new RestingBidScannerStrategy();
        using var runner = new ScannerStrategyRunner(
            entry,
            strategy,
            new ManualTestClock(1_000_000_000L),
            new RuntimeLogStore(),
            liveOrderSubmitter: req =>
            {
                submitted.Add(req);
                return req.ClientOrderId.Value;
            },
            liveOrderCanceler: cid => canceled.Add(cid));

        runner.Start([sym]);
        runner.OnQuote(MakeQuote(sym, -12m, -11m));
        Assert.Single(submitted);

        // Simulate an external fill creating a +1 live position and a resting order
        var fillOrder = new Order
        {
            OrderId = new OrderId("ORD-FILL"),
            ClientOrderId = new ClientOrderId("LIVEFILL1"),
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
            StrategyId = new StrategyId("test-live"),
            AccountId = new AccountId("ACC-1"),
            CreatedTimestamp = Now(1),
            UpdatedTimestamp = Now(1),
            SecondLeg = new OrderSpreadLeg(new InstrumentId("TXF202608"), OrderSide.Sell),
        };
        runner.OnOrderEvent(new OrderEvent
        {
            Envelope = new EventEnvelope
            {
                EventId = EventId.New(),
                EventTimestampNs = Now(1).Value,
                ReceiveTimestampNs = Now(1).Value,
                Source = "test-live",
            },
            Kind = OrderEventKind.Filled,
            Order = fillOrder,
            Fill = new Fill
            {
                FillId = new FillId("F-1"),
                OrderId = fillOrder.OrderId,
                InstrumentId = sym,
                Price = new Price(-11m),
                Quantity = new Quantity(1m),
                Side = OrderSide.Buy,
                Commission = new Money(50m),
                Currency = "TWD",
                EventTimestamp = Now(1),
                ReceiveTimestamp = Now(1),
            },
        });

        runner.TriggerFlatten();

        Assert.Equal("Stopped", runner.CaptureSnapshot().State);
        Assert.Single(canceled);
        // Should have emitted a Sell flattening spread order for 1 lot
        Assert.Equal(2, submitted.Count);
        Assert.Equal(OrderSide.Sell, submitted[1].Side);
        Assert.Equal(1m, submitted[1].Quantity.Value);
        Assert.True(submitted[1].IsSpreadOrder);
    }

    [Fact]
    public void REQ014_AC05_ScannerStrategyStore_PersistsAndReloadsDocumentAtomically()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"owl-scanner-store-{Guid.NewGuid():N}");
        try
        {
            var store = ScannerStrategyStore.ForDirectory(tempDir);
            var empty = store.Load();
            Assert.Empty(empty.Entries);

            var doc = new ScannerStrategyDocument
            {
                Version = 1,
                SelectedEntryId = "scan-1",
                Entries =
                [
                    new ScannerStrategyEntry
                    {
                        Id = "scan-1",
                        DisplayName = "台指跨月掃描",
                        StrategyId = "calendar-spread-scanner",
                        ExecutionMode = "sim",
                        UniverseSource = "custom-list",
                        UniverseFilter = new ScannerUniverseFilterDto
                        {
                            ProductPrefixes = ["TXF"],
                            ExplicitSymbols = ["TXF202607/202608"],
                        },
                        PointValueTwd = 200m,
                        FeePerLotTwd = 50m,
                        StrategyParameters = new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["EntryBidThreshold"] = "-10",
                        },
                        RiskLimits = new ScannerRiskLimitsDto
                        {
                            MaxWorkingOrders = 12,
                            MaxTotalOpenLots = 6,
                            MaxOrdersPerSecond = 3,
                            MaxDailyLossTwd = 25_000m,
                        },
                    },
                ],
            };

            store.Save(doc);
            var reloaded = store.Load();
            Assert.Equal("scan-1", reloaded.SelectedEntryId);
            var entry = Assert.Single(reloaded.Entries);
            Assert.Equal("台指跨月掃描", entry.DisplayName);
            Assert.Equal(12, entry.RiskLimits.MaxWorkingOrders);
            Assert.Equal(25_000m, entry.RiskLimits.MaxDailyLossTwd);
            Assert.Equal("-10", entry.StrategyParameters["EntryBidThreshold"]);
            Assert.Empty(Directory.GetFiles(tempDir, "*.tmp"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void REQ014_AC07_Runner_EnforcesPerStrategyRiskLimits()
    {
        var clock = new ManualTestClock(10_000_000_000L);
        var sym = new InstrumentId("TXF202607/202608");

        // 1. MaxWorkingOrders & MaxOrdersPerSecond
        var riskStrategy = new BurstOrderScannerStrategy();
        var limits = new ScannerRiskLimitsDto
        {
            MaxWorkingOrders = 2,
            MaxTotalOpenLots = 5,
            MaxOrdersPerSecond = 2,
            MaxDailyLossTwd = 10_000m,
        };
        using var runner = CreateRunnerWith(riskStrategy, clock: clock, riskLimits: limits);
        runner.Start([sym]);
        runner.OnQuote(MakeQuote(sym, -12m, -11m));

        // Burst strategy tries to place 4 resting orders in 1 quote -> capped at 2
        Assert.Equal(2, runner.CaptureSnapshot().Kpi.WorkingOrders);

        // 2. MaxTotalOpenLots
        var lotStrategy = new OpenLotBurstScannerStrategy();
        using var lotRunner = CreateRunnerWith(
            lotStrategy,
            clock: clock,
            riskLimits: new ScannerRiskLimitsDto
            {
                MaxWorkingOrders = 10,
                MaxTotalOpenLots = 2,
                MaxOrdersPerSecond = 10,
                MaxDailyLossTwd = 50_000m,
            });
        lotRunner.Start([sym]);
        lotRunner.OnQuote(MakeQuote(sym, -12m, -11m));
        Assert.Equal(2, lotRunner.CaptureSnapshot().Kpi.TotalOpenLots);

        // 3. MaxDailyLossTwd
        var lossStrategy = new DailyLossScannerStrategy();
        using var lossRunner = CreateRunnerWith(
            lossStrategy,
            clock: clock,
            riskLimits: new ScannerRiskLimitsDto
            {
                MaxWorkingOrders = 10,
                MaxTotalOpenLots = 10,
                MaxOrdersPerSecond = 10,
                MaxDailyLossTwd = 500m,
            });
        lossRunner.Start([sym]);
        // Quote 1: Buy 1 at -11 -> RealizedPnL = -50
        lossRunner.OnQuote(MakeQuote(sym, -12m, -11m));
        // Quote 2: market drops to bid=-15, ask=-14 -> UnrealizedPnL = (-15 - (-11)) * 200 = -800 -> TotalPnL = -850 <= -500
        lossRunner.OnQuote(MakeQuote(sym, -15m, -14m));
        // Strategy tries to add a second lot on quote 2 -> blocked by MaxDailyLossTwd
        Assert.Equal(1, lossRunner.CaptureSnapshot().Kpi.TotalOpenLots);
    }

    [Fact]
    public void REQ014_AC05_Runner_TracksDirtyRowsAndCapsSymbolDetailLogsAt100()
    {
        var symA = new InstrumentId("TXF202607/202608");
        var symB = new InstrumentId("MXF202607/202608");
        var strategy = new ChattyLoggingScannerStrategy();
        using var runner = CreateRunnerWith(strategy);
        runner.Start([symA, symB]);

        // Initial start marks all universe rows dirty
        var initialDirty = runner.ConsumeDirtyRows();
        Assert.Equal(2, initialDirty.Count);
        Assert.Empty(runner.ConsumeDirtyRows());

        // Quote only for symA marks only symA dirty
        var depthQuote = MakeQuote(symA, -12m, -11m) with
        {
            Bids =
            [
                new OrderBookLevel(new Price(-12m), new Quantity(5m)),
                new OrderBookLevel(new Price(-13m), new Quantity(9m)),
            ],
            Asks =
            [
                new OrderBookLevel(new Price(-11m), new Quantity(4m)),
                new OrderBookLevel(new Price(-10m), new Quantity(7m)),
            ],
        };
        runner.OnQuote(depthQuote);

        var dirty = runner.ConsumeDirtyRows();
        var row = Assert.Single(dirty);
        Assert.Equal(symA.Value, row.Symbol);
        Assert.Equal(-12m, row.Bid1);
        Assert.Equal(-11m, row.Ask1);

        var detail = runner.GetSymbolDetail(symA.Value);
        Assert.NotNull(detail);
        Assert.Equal(2, detail!.Bids.Count);
        Assert.Equal(-13m, detail.Bids[1].Price);
        Assert.Equal(100, detail.Events.Count);
    }

    [Fact]
    public void REQ014_AC05_Runner_RunsBuiltInCalendarSpreadScannerStrategy_EndToEndInSimMode()
    {
        var strategy = new CalendarSpreadScannerStrategy
        {
            EntryBidThreshold = -10m,
            ExitAskThreshold = -5m,
            MaxSpreadWidth = 5m,
            OrderLots = 1,
            MaxOpenSymbols = 3,
        };
        using var runner = CreateRunnerWith(strategy);
        var sym = new InstrumentId("TXF202607/202608");
        runner.Start([sym]);

        // Entry quote: Ask=-11 <= -10 -> fills Buy 1 @ -11
        runner.OnQuote(MakeQuote(sym, -12m, -11m));
        var midSnap = runner.CaptureSnapshot();
        Assert.Equal(1, midSnap.Kpi.TotalOpenLots);
        Assert.Equal(3, midSnap.Columns.Count);
        var midRow = Assert.Single(midSnap.Rows);
        Assert.Equal("1", midRow.CustomColumns["spreadWidth"]);
        Assert.Equal("-11.5", midRow.CustomColumns["midPrice"]);

        // Exit quote: Bid=-5 >= -5 -> fills Sell 1 @ -5 -> (+6 * 200) - (2 * 50) = +1100m
        runner.OnQuote(MakeQuote(sym, -5m, -4m));
        var exitSnap = runner.CaptureSnapshot();
        Assert.Equal(0, exitSnap.Kpi.TotalOpenLots);
        Assert.Equal(1100m, exitSnap.Kpi.RealizedPnL);
    }

    [Fact]
    public void REQ014_AC07_Runner_RateLimitResetsAfterOneSecond_AndRestingOrdersCountTowardMaxLots()
    {
        var clock = new ManualTestClock(20_000_000_000L);
        var sym = new InstrumentId("TXF202607/202608");

        // Independent MaxOrdersPerSecond = 2 with generous MaxWorkingOrders = 10 & MaxTotalOpenLots = 10
        using var rateRunner = CreateRunnerWith(
            new BurstOrderScannerStrategy(),
            clock: clock,
            riskLimits: new ScannerRiskLimitsDto
            {
                MaxWorkingOrders = 10,
                MaxTotalOpenLots = 10,
                MaxOrdersPerSecond = 2,
                MaxDailyLossTwd = 50_000m,
            });
        rateRunner.Start([sym]);
        rateRunner.OnQuote(MakeQuote(sym, -12m, -11m));
        Assert.Equal(2, rateRunner.CaptureSnapshot().Kpi.WorkingOrders);

        // Advance clock by 1001ms -> sliding window resets and 2 more resting orders are allowed
        clock.AdvanceMs(1001);
        rateRunner.OnQuote(MakeQuote(sym, -12m, -11m));
        Assert.Equal(4, rateRunner.CaptureSnapshot().Kpi.WorkingOrders);

        // Resting orders count toward MaxTotalOpenLots (limit 2, 4 resting 1-lot bids attempted -> capped at 2)
        using var restingLotRunner = CreateRunnerWith(
            new BurstOrderScannerStrategy(),
            clock: clock,
            riskLimits: new ScannerRiskLimitsDto
            {
                MaxWorkingOrders = 10,
                MaxTotalOpenLots = 2,
                MaxOrdersPerSecond = 10,
                MaxDailyLossTwd = 50_000m,
            });
        restingLotRunner.Start([sym]);
        restingLotRunner.OnQuote(MakeQuote(sym, -12m, -11m));
        Assert.Equal(2, restingLotRunner.CaptureSnapshot().Kpi.WorkingOrders);
    }

    [Fact]
    public void REQ014_AC07_Runner_LiveFillDeduplication_AndIdempotentFlatten()
    {
        var submitted = new List<OrderRequest>();
        var sym = new InstrumentId("TXF202607/202608");
        var entry = new ScannerStrategyEntry
        {
            Id = "live-dedup",
            StrategyId = "test-live",
            ExecutionMode = "live",
            AccountId = "ACC-1",
            PointValueTwd = 200m,
            FeePerLotTwd = 50m,
        };
        using var runner = new ScannerStrategyRunner(
            entry,
            new RestingBidScannerStrategy(),
            new ManualTestClock(1_000_000_000L),
            liveOrderSubmitter: req =>
            {
                submitted.Add(req);
                return req.ClientOrderId.Value;
            });

        runner.Start([sym]);
        var fillEvt = new OrderEvent
        {
            Envelope = new EventEnvelope
            {
                EventId = EventId.New(),
                EventTimestampNs = Now(1).Value,
                ReceiveTimestampNs = Now(1).Value,
                Source = "test-live",
            },
            Kind = OrderEventKind.Filled,
            Order = new Order
            {
                OrderId = new OrderId("ORD-DUP"),
                ClientOrderId = new ClientOrderId("LIVEDUP1"),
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
                StrategyId = new StrategyId("test-live"),
                AccountId = new AccountId("ACC-1"),
                CreatedTimestamp = Now(1),
                UpdatedTimestamp = Now(1),
                SecondLeg = new OrderSpreadLeg(new InstrumentId("TXF202608"), OrderSide.Sell),
            },
            Fill = new Fill
            {
                FillId = new FillId("DUP-FILL-1"),
                OrderId = new OrderId("ORD-DUP"),
                InstrumentId = sym,
                Price = new Price(-11m),
                Quantity = new Quantity(1m),
                Side = OrderSide.Buy,
                Commission = new Money(50m),
                Currency = "TWD",
                EventTimestamp = Now(1),
                ReceiveTimestamp = Now(1),
            },
        };

        // Deliver the same FillId twice -> position must remain 1, not 2
        runner.OnOrderEvent(fillEvt);
        runner.OnOrderEvent(fillEvt);
        Assert.Equal(1, runner.CaptureSnapshot().Kpi.TotalOpenLots);

        // TriggerFlatten called twice -> emits only 1 live flattening order
        runner.TriggerFlatten();
        runner.TriggerFlatten();
        Assert.Single(submitted);
        Assert.Equal(OrderSide.Sell, submitted[0].Side);
    }

    [Fact]
    public void REQ014_AC06_Runner_FaultsOnInfiniteReentrantRetryInOnOrderEvent_InsteadOfHanging()
    {
        var logSink = new RuntimeLogStore();
        var sym = new InstrumentId("TXF202607/202608");
        var strategy = new InfiniteRetryOnRejectedScannerStrategy();
        using var runner = CreateRunnerWith(
            strategy,
            logSink: logSink,
            riskLimits: new ScannerRiskLimitsDto
            {
                MaxWorkingOrders = 10,
                MaxTotalOpenLots = 10,
                MaxOrdersPerSecond = 1,
                MaxDailyLossTwd = 50_000m,
            });
        runner.Start([sym]);

        // Quote places a resting order and then triggers a rate-limited rejection that loops in OnOrderEvent
        runner.OnQuote(MakeQuote(sym, -12m, -11m));

        var snap = runner.CaptureSnapshot();
        Assert.Equal("Faulted", snap.State);
        Assert.Contains("drain exceeded", snap.LastError ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, snap.Kpi.WorkingOrders);
        Assert.Equal(ScannerStrategyRunner.MaxOrderEventDrainIterations, strategy.OnOrderEventCalls);

        // TriggerFlatten must still succeed without deadlocking or hanging
        runner.TriggerFlatten();
        Assert.Equal("Stopped", runner.CaptureSnapshot().State);
    }

    [Fact]
    public void REQ014_AC07_Runner_MultiSymbolMaxTotalOpenLots_AggregatesRestingOrdersAcrossAllSymbols()
    {
        var symA = new InstrumentId("TXF202607/202608");
        var symB = new InstrumentId("MXF202607/202608");
        var symC = new InstrumentId("FXF202607/202608");
        using var runner = CreateRunnerWith(
            new PerSymbolSingleRestingBidScannerStrategy(),
            riskLimits: new ScannerRiskLimitsDto
            {
                MaxWorkingOrders = 10,
                MaxTotalOpenLots = 2,
                MaxOrdersPerSecond = 10,
                MaxDailyLossTwd = 50_000m,
            });

        runner.Start([symA, symB, symC]);
        runner.OnQuote(MakeQuote(symA, -12m, -11m));
        runner.OnQuote(MakeQuote(symB, -12m, -11m));
        runner.OnQuote(MakeQuote(symC, -12m, -11m));

        var snap = runner.CaptureSnapshot();
        Assert.Equal(2, snap.Kpi.WorkingOrders);
        Assert.Equal(1, snap.Rows.Single(r => r.Symbol == symA.Value).WorkingOrderCount);
        Assert.Equal(1, snap.Rows.Single(r => r.Symbol == symB.Value).WorkingOrderCount);
        Assert.Equal(0, snap.Rows.Single(r => r.Symbol == symC.Value).WorkingOrderCount);
    }

    [Fact]
    public void REQ014_AC05_EmptyTwoSidedQuote_PreservesUnrealizedPnLAndDoesNotTripMaxDailyLoss()
    {
        var sym = new InstrumentId("TXF202607/202608");

        // 1. Direct matcher check: Long 1 at +100m, bid=99 -> UnrealizedPnL = -200m
        var matcher = new ScannerSimulatedMatcher(pointValueTwd: 200m, feePerLotTwd: 50m);
        matcher.OnQuote(MakeQuote(sym, bid: 99m, ask: 100m));
        matcher.SubmitOrder(MakeSpreadOrder(sym, OrderSide.Buy, 100m, 1, TimeInForce.ImmediateOrCancel, "OPEN1"), Now(1));
        Assert.Equal(-200m, matcher.GetPosition(sym).UnrealizedPnL);

        // Two-sided empty quote (prices 0m, sizes 0m) must NOT overwrite UnrealizedPnL to -20,000m
        var emptyQuote = new QuoteTick
        {
            InstrumentId = sym,
            BidPrice = Price.Zero,
            AskPrice = Price.Zero,
            BidSize = Quantity.Zero,
            AskSize = Quantity.Zero,
            EventTimestamp = Now(2),
            ReceiveTimestamp = Now(2),
        };
        matcher.OnQuote(emptyQuote);
        Assert.Equal(-200m, matcher.GetPosition(sym).UnrealizedPnL);

        // 2. Runner check: empty quote must not falsely trip MaxDailyLossTwd = 1000m
        var strategy = new TwoStepBuyScannerStrategy();
        using var runner = CreateRunnerWith(
            strategy,
            riskLimits: new ScannerRiskLimitsDto
            {
                MaxWorkingOrders = 10,
                MaxTotalOpenLots = 10,
                MaxOrdersPerSecond = 10,
                MaxDailyLossTwd = 1_000m,
            });
        runner.Start([sym]);
        runner.OnQuote(MakeQuote(sym, bid: 99m, ask: 100m)); // fills lot 1 @ 100, Realized=-50, Unrealized=-200 => Total=-250
        runner.OnQuote(emptyQuote); // must preserve Unrealized=-200 (not -20,000)
        Assert.Equal(-200m, runner.CaptureSnapshot().Kpi.UnrealizedPnL);

        // Next valid quote allows lot 2 because MaxDailyLossTwd was NOT falsely tripped
        runner.OnQuote(MakeQuote(sym, bid: 99m, ask: 100m));
        Assert.Equal(2, runner.CaptureSnapshot().Kpi.TotalOpenLots);
    }

    [Fact]
    public void REQ014_AC06_Runner_StopFaultsAndCancelsSimWorkingOrders_WhenOnStopThrows()
    {
        var logSink = new RuntimeLogStore();
        var sym = new InstrumentId("TXF202607/202608");
        using var runner = CreateRunnerWith(new ThrowingOnStopWithRestingBidScannerStrategy(), logSink: logSink);
        runner.Start([sym]);
        runner.OnQuote(MakeQuote(sym, -12m, -11m));
        Assert.Equal(1, runner.CaptureSnapshot().Kpi.WorkingOrders);

        runner.Stop();

        var snap = runner.CaptureSnapshot();
        Assert.Equal("Faulted", snap.State);
        Assert.Contains("stop boom", snap.LastError ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, snap.Kpi.WorkingOrders);
        var errors = logSink.Query(new RuntimeLogQueryOptions { Category = RuntimeLogCategory.Strategy, MinLevel = RuntimeLogLevel.Error });
        Assert.Contains(errors, l => l.Message.Contains("stop boom", StringComparison.OrdinalIgnoreCase));

        // By contrast, TriggerFlatten with a throwing OnStop still ends in Stopped with 0 working orders
        using var flattenRunner = CreateRunnerWith(new ThrowingOnStopWithRestingBidScannerStrategy(), logSink: logSink);
        flattenRunner.Start([sym]);
        flattenRunner.OnQuote(MakeQuote(sym, -12m, -11m));
        flattenRunner.TriggerFlatten();
        Assert.Equal("Stopped", flattenRunner.CaptureSnapshot().State);
        Assert.Equal(0, flattenRunner.CaptureSnapshot().Kpi.WorkingOrders);
    }

    [Fact]
    public void REQ014_AC07_Runner_LiveSyncTerminalCallbackLeavesNoGhostOrder_AndRejectsInvalidSingleLegPrice()
    {
        var symSpread = new InstrumentId("TXF202607/202608");
        var symSingle = new InstrumentId("TXF202607");
        var submitted = new List<OrderRequest>();
        var entry = new ScannerStrategyEntry
        {
            Id = "live-sync",
            StrategyId = "test-live-sync",
            ExecutionMode = "live",
            AccountId = "ACC-1",
            PointValueTwd = 200m,
            FeePerLotTwd = 50m,
            RiskLimits = new ScannerRiskLimitsDto
            {
                MaxWorkingOrders = 10,
                MaxTotalOpenLots = 10,
                MaxOrdersPerSecond = 1,
                MaxDailyLossTwd = 50_000m,
            },
        };

        // Sub-case A: synchronous terminal Rejected callback inside liveOrderSubmitter must NOT leave ghost PendingSubmit order
        ScannerStrategyRunner? syncRunner = null;
        var strategyA = new RestingBidScannerStrategy();
        syncRunner = new ScannerStrategyRunner(
            entry,
            strategyA,
            new ManualTestClock(1_000_000_000L),
            liveOrderSubmitter: req =>
            {
                submitted.Add(req);
                var rejectedOrder = new Order
                {
                    OrderId = new OrderId("BRK-REJ-1"),
                    ClientOrderId = req.ClientOrderId,
                    InstrumentId = req.InstrumentId,
                    Side = req.Side,
                    OrderType = req.OrderType,
                    OriginalQuantity = req.Quantity,
                    FilledQuantity = Quantity.Zero,
                    LeavesQuantity = Quantity.Zero,
                    ClosedQuantity = req.Quantity,
                    LimitPrice = req.LimitPrice,
                    TimeInForce = req.TimeInForce,
                    Status = OrderStatus.Rejected,
                    StrategyId = req.StrategyId,
                    AccountId = req.AccountId,
                    CreatedTimestamp = Now(1),
                    UpdatedTimestamp = Now(1),
                    RejectReason = "Broker rejected synchronously",
                    SecondLeg = req.SecondLeg,
                };
                syncRunner!.OnOrderEvent(new OrderEvent
                {
                    Envelope = new EventEnvelope
                    {
                        EventId = EventId.New(),
                        EventTimestampNs = Now(1).Value,
                        ReceiveTimestampNs = Now(1).Value,
                        Source = "test-live-sync",
                    },
                    Kind = OrderEventKind.Rejected,
                    Order = rejectedOrder,
                    Reason = rejectedOrder.RejectReason,
                });
                return req.ClientOrderId.Value;
            });

        using (syncRunner)
        {
            syncRunner.Start([symSpread]);
            syncRunner.OnQuote(MakeQuote(symSpread, -12m, -11m));
            Assert.Single(submitted);
            Assert.Equal(0, syncRunner.CaptureSnapshot().Kpi.WorkingOrders);
            Assert.Empty(syncRunner.GetSymbolDetail(symSpread.Value)!.WorkingOrders);
        }

        // Sub-case B: invalid single-leg limit price (<= 0m) is denied before rate-limit bucket or liveOrderSubmitter
        var liveSingleSubmitted = new List<OrderRequest>();
        var singleStrategy = new InvalidThenValidSingleLegLiveScannerStrategy();
        using var singleRunner = new ScannerStrategyRunner(
            entry,
            singleStrategy,
            new ManualTestClock(2_000_000_000L),
            liveOrderSubmitter: req =>
            {
                liveSingleSubmitted.Add(req);
                return req.ClientOrderId.Value;
            });
        singleRunner.Start([symSingle]);
        singleRunner.OnQuote(MakeQuote(symSingle, 20_000m, 20_001m));

        // 0m and -5m single-leg orders were denied locally; the 20,000m order succeeded despite MaxOrdersPerSecond = 1
        var acceptedReq = Assert.Single(liveSingleSubmitted);
        Assert.Equal(20_000m, acceptedReq.LimitPrice!.Value.Value);
        Assert.Equal(2, singleStrategy.RejectedReasons.Count);
    }

    private static ScannerStrategyRunner CreateRunnerWith(
        ScannerStrategyBase strategy,
        IClock? clock = null,
        IRuntimeLogSink? logSink = null,
        ScannerRiskLimitsDto? riskLimits = null)
    {
        var entry = new ScannerStrategyEntry
        {
            Id = "test-entry",
            StrategyId = strategy.StrategyId,
            ExecutionMode = "sim",
            PointValueTwd = 200m,
            FeePerLotTwd = 50m,
            RiskLimits = riskLimits ?? new ScannerRiskLimitsDto(),
        };

        return new ScannerStrategyRunner(
            entry,
            strategy,
            clock ?? new ManualTestClock(1_000_000_000L),
            logSink);
    }

    private static QuoteTick MakeQuote(InstrumentId symbol, decimal bid, decimal ask) => new()
    {
        InstrumentId = symbol,
        BidPrice = new Price(bid),
        AskPrice = new Price(ask),
        BidSize = new Quantity(5m),
        AskSize = new Quantity(5m),
        EventTimestamp = Now(1),
        ReceiveTimestamp = Now(1),
    };

    private static OrderRequest MakeSpreadOrder(
        InstrumentId symbol,
        OrderSide side,
        decimal price,
        int qty,
        TimeInForce tif,
        string clientOrderId)
    {
        var parsed = CalendarSpreadSymbol.TryParse(symbol, out var spread, out _)
            ? spread!
            : throw new InvalidOperationException($"Invalid spread {symbol}");
        var secondSide = side == OrderSide.Buy ? OrderSide.Sell : OrderSide.Buy;
        return new OrderRequest
        {
            InstrumentId = symbol,
            Side = side,
            OrderType = OrderType.Limit,
            Quantity = new Quantity(qty),
            LimitPrice = new Price(price),
            TimeInForce = tif,
            StrategyId = new StrategyId("test-scanner"),
            ClientOrderId = new ClientOrderId(clientOrderId),
            SecondLeg = new OrderSpreadLeg(parsed.FarLeg, secondSide),
        };
    }

    private static UtcNanoseconds Now(long seq) => new(1_700_000_000_000_000_000L + (seq * 1_000_000L));

    private sealed class ManualTestClock : IClock
    {
        private long _nowNs;

        public ManualTestClock(long initialNs) => _nowNs = initialNs;

        public long UtcNowNs => _nowNs;

        public DateTimeOffset UtcNow => DateTimeOffset.FromUnixTimeMilliseconds(_nowNs / 1_000_000L);

        public void AdvanceMs(long ms) => _nowNs += ms * 1_000_000L;

        public Guid Schedule(long timestampNs, Action callback) => Guid.NewGuid();

        public bool Cancel(Guid timerId) => false;
    }

    private sealed class ThrowingOnQuoteScannerStrategy : ScannerStrategyBase
    {
        public override void OnQuote(InstrumentId symbol, QuoteTick quote) =>
            throw new InvalidOperationException("boom in scanner strategy");
    }

    private sealed class RestingBidScannerStrategy : ScannerStrategyBase
    {
        private bool _submitted;

        public override void OnQuote(InstrumentId symbol, QuoteTick quote)
        {
            if (_submitted)
            {
                return;
            }

            _submitted = true;
            Context.SubmitSpreadLimitOrder(symbol, OrderSide.Buy, quote.BidPrice.Value - 5m, 1, TimeInForce.Day, "rest");
        }
    }

    private sealed class RestingBidAndLongPositionScannerStrategy : ScannerStrategyBase
    {
        private bool _submitted;

        public override void OnQuote(InstrumentId symbol, QuoteTick quote)
        {
            if (_submitted)
            {
                return;
            }

            _submitted = true;
            Context.SubmitSpreadLimitOrder(symbol, OrderSide.Buy, quote.AskPrice.Value, 1, TimeInForce.ImmediateOrCancel, "fill");
            Context.SubmitSpreadLimitOrder(symbol, OrderSide.Buy, quote.BidPrice.Value - 5m, 1, TimeInForce.Day, "rest");
        }

        public void TryForceSubmitAfterFlatten(InstrumentId symbol)
        {
            if (HasContext)
            {
                Context.SubmitSpreadLimitOrder(symbol, OrderSide.Buy, -20m, 1, TimeInForce.Day, "post-flatten");
            }
        }
    }

    private sealed class BurstOrderScannerStrategy : ScannerStrategyBase
    {
        public override void OnQuote(InstrumentId symbol, QuoteTick quote)
        {
            for (var i = 0; i < 4; i++)
            {
                Context.SubmitSpreadLimitOrder(symbol, OrderSide.Buy, quote.BidPrice.Value - 10m - i, 1, TimeInForce.Day, $"burst-{i}");
            }
        }
    }

    private sealed class OpenLotBurstScannerStrategy : ScannerStrategyBase
    {
        public override void OnQuote(InstrumentId symbol, QuoteTick quote)
        {
            for (var i = 0; i < 4; i++)
            {
                Context.SubmitSpreadLimitOrder(symbol, OrderSide.Buy, quote.AskPrice.Value, 1, TimeInForce.ImmediateOrCancel, $"lot-{i}");
            }
        }
    }

    private sealed class DailyLossScannerStrategy : ScannerStrategyBase
    {
        public override void OnQuote(InstrumentId symbol, QuoteTick quote)
        {
            Context.SubmitSpreadLimitOrder(symbol, OrderSide.Buy, quote.AskPrice.Value, 1, TimeInForce.ImmediateOrCancel, "buy-on-quote");
        }
    }

    private sealed class ChattyLoggingScannerStrategy : ScannerStrategyBase
    {
        public override void OnQuote(InstrumentId symbol, QuoteTick quote)
        {
            for (var i = 0; i < 125; i++)
            {
                Context.SetRowState(symbol, ScannerSignalState.Watching, $"tick-{i}");
            }
        }
    }

    private sealed class InfiniteRetryOnRejectedScannerStrategy : ScannerStrategyBase
    {
        public int OnOrderEventCalls { get; private set; }

        public override void OnQuote(InstrumentId symbol, QuoteTick quote)
        {
            // First order succeeds and rests; second order hits MaxOrdersPerSecond=1 -> Rejected -> infinite retry loop
            Context.SubmitSpreadLimitOrder(symbol, OrderSide.Buy, quote.BidPrice.Value - 5m, 1, TimeInForce.Day, "rest");
            Context.SubmitSpreadLimitOrder(symbol, OrderSide.Buy, quote.BidPrice.Value - 6m, 1, TimeInForce.Day, "rate-limit-trigger");
        }

        public override void OnOrderEvent(OrderEvent orderEvent)
        {
            OnOrderEventCalls++;
            if (orderEvent.Kind == OrderEventKind.Rejected)
            {
                Context.SubmitSpreadLimitOrder(orderEvent.Order.InstrumentId, OrderSide.Buy, -20m, 1, TimeInForce.Day, "retry");
            }
        }
    }

    private sealed class PerSymbolSingleRestingBidScannerStrategy : ScannerStrategyBase
    {
        private readonly HashSet<InstrumentId> _submitted = [];

        public override void OnQuote(InstrumentId symbol, QuoteTick quote)
        {
            if (_submitted.Add(symbol))
            {
                Context.SubmitSpreadLimitOrder(symbol, OrderSide.Buy, quote.BidPrice.Value - 5m, 1, TimeInForce.Day, "multi-rest");
            }
        }
    }

    private sealed class TwoStepBuyScannerStrategy : ScannerStrategyBase
    {
        public override void OnQuote(InstrumentId symbol, QuoteTick quote)
        {
            if (quote.AskSize.Value <= 0m)
            {
                return;
            }

            Context.SubmitSpreadLimitOrder(symbol, OrderSide.Buy, quote.AskPrice.Value, 1, TimeInForce.ImmediateOrCancel, "step-buy");
        }
    }

    private sealed class ThrowingOnStopWithRestingBidScannerStrategy : ScannerStrategyBase
    {
        private bool _submitted;

        public override void OnQuote(InstrumentId symbol, QuoteTick quote)
        {
            if (!_submitted)
            {
                _submitted = true;
                Context.SubmitSpreadLimitOrder(symbol, OrderSide.Buy, quote.BidPrice.Value - 5m, 1, TimeInForce.Day, "rest-before-stop");
            }
        }

        public override void OnStop() => throw new InvalidOperationException("stop boom");
    }

    private sealed class InvalidThenValidSingleLegLiveScannerStrategy : ScannerStrategyBase
    {
        public List<string> RejectedReasons { get; } = [];

        public override void OnQuote(InstrumentId symbol, QuoteTick quote)
        {
            Context.SubmitSingleLimitOrder(symbol, OrderSide.Buy, 0m, 1, TimeInForce.Day, "bad-zero");
            Context.SubmitSingleLimitOrder(symbol, OrderSide.Buy, -5m, 1, TimeInForce.Day, "bad-neg");
            Context.SubmitSingleLimitOrder(symbol, OrderSide.Buy, 20_000m, 1, TimeInForce.Day, "valid");
        }

        public override void OnOrderEvent(OrderEvent orderEvent)
        {
            if (orderEvent.Kind == OrderEventKind.Rejected && orderEvent.Reason is not null)
            {
                RejectedReasons.Add(orderEvent.Reason);
            }
        }
    }

    [Fact]
    public void REQ014_AC05_MultiProductScanner_UsesPerProductPointValue_InBothSimAndLiveAccounting()
    {
        var instrumentsPath = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "config", "instruments.taifex.json"));
        var specLookup = QuantTrading.TradingCalendar.TaifexMarketDataSpecLookup.Load(instrumentsPath);
        var pointValueResolver = ChartHostFactory.CreateScannerPointValueResolver(specLookup);

        var txSpread = new InstrumentId("TX-202701/202702");
        var mxSpread = new InstrumentId("MX-202701/202702");
        var tmxSpread = new InstrumentId("TMX-202701/202702");
        var customSpread = new InstrumentId("CUSTOM-202701/202702");

        Assert.Equal(200m, pointValueResolver(txSpread));
        Assert.Equal(50m, pointValueResolver(mxSpread));
        Assert.Equal(10m, pointValueResolver(tmxSpread));
        Assert.Equal(0m, pointValueResolver(customSpread));

        // 1. Simulated mode: +1 TX (+200 TWD/pt) and +1 MX (+50 TWD/pt) both move +1 pt -> +250 TWD gross (not +400 TWD)
        var simEntry = new ScannerStrategyEntry
        {
            Id = "multi-prod-sim",
            StrategyId = "multi-prod-test",
            ExecutionMode = "sim",
            PointValueTwd = 200m,
            FeePerLotTwd = 0m,
        };
        var simStrategy = new BuyOnceThenCloseOnTargetScannerStrategy();
        using var simRunner = new ScannerStrategyRunner(
            simEntry,
            simStrategy,
            pointValueResolver: pointValueResolver);
        simRunner.Start([txSpread, mxSpread]);

        // Enter long 1 lot each at ask = -10
        simRunner.OnQuote(CreateQuote(txSpread, bid: -11m, ask: -10m, bidSize: 5m, askSize: 5m));
        simRunner.OnQuote(CreateQuote(mxSpread, bid: -11m, ask: -10m, bidSize: 5m, askSize: 5m));

        // Move bid up +1 pt to -9 -> TX unrealized = +200m, MX unrealized = +50m, total = +250m
        simRunner.OnQuote(CreateQuote(txSpread, bid: -9m, ask: -8m, bidSize: 5m, askSize: 5m));
        simRunner.OnQuote(CreateQuote(mxSpread, bid: -9m, ask: -8m, bidSize: 5m, askSize: 5m));

        var simMidSnap = simRunner.CaptureSnapshot();
        Assert.Equal(250m, simMidSnap.Kpi.UnrealizedPnL);
        Assert.Equal(200m, Assert.Single(simMidSnap.Rows, r => r.Symbol == txSpread.Value).UnrealizedPnL);
        Assert.Equal(50m, Assert.Single(simMidSnap.Rows, r => r.Symbol == mxSpread.Value).UnrealizedPnL);

        // Close both at bid = -9 -> realized = +250m (200m + 50m)
        simStrategy.ShouldClose = true;
        simRunner.OnQuote(CreateQuote(txSpread, bid: -9m, ask: -8m, bidSize: 5m, askSize: 5m));
        simRunner.OnQuote(CreateQuote(mxSpread, bid: -9m, ask: -8m, bidSize: 5m, askSize: 5m));

        var simClosedSnap = simRunner.CaptureSnapshot();
        Assert.Equal(250m, simClosedSnap.Kpi.RealizedPnL);
        Assert.Equal(0m, simClosedSnap.Kpi.UnrealizedPnL);
        Assert.Equal(200m, Assert.Single(simClosedSnap.Rows, r => r.Symbol == txSpread.Value).RealizedPnL);
        Assert.Equal(50m, Assert.Single(simClosedSnap.Rows, r => r.Symbol == mxSpread.Value).RealizedPnL);

        // 2. Live mode accounting: same +1 pt move on TX & MX -> +250m unrealized and +250m realized
        var liveEntry = new ScannerStrategyEntry
        {
            Id = "multi-prod-live",
            StrategyId = "multi-prod-test",
            ExecutionMode = "live",
            AccountId = "ACC-01",
            PointValueTwd = 200m,
            FeePerLotTwd = 0m,
        };
        using var liveRunner = new ScannerStrategyRunner(
            liveEntry,
            new PassiveScannerStrategy(),
            liveOrderSubmitter: req => req.ClientOrderId.Value,
            liveOrderCanceler: _ => { },
            pointValueResolver: pointValueResolver);
        liveRunner.Start([txSpread, mxSpread]);

        liveRunner.OnOrderEvent(CreateLiveFillEvent(txSpread, OrderSide.Buy, -10m, "L-TX-1", "F-TX-1"));
        liveRunner.OnOrderEvent(CreateLiveFillEvent(mxSpread, OrderSide.Buy, -10m, "L-MX-1", "F-MX-1"));
        liveRunner.OnQuote(CreateQuote(txSpread, bid: -9m, ask: -8m, bidSize: 5m, askSize: 5m));
        liveRunner.OnQuote(CreateQuote(mxSpread, bid: -9m, ask: -8m, bidSize: 5m, askSize: 5m));

        var liveMidSnap = liveRunner.CaptureSnapshot();
        Assert.Equal(250m, liveMidSnap.Kpi.UnrealizedPnL);
        Assert.Equal(200m, Assert.Single(liveMidSnap.Rows, r => r.Symbol == txSpread.Value).UnrealizedPnL);
        Assert.Equal(50m, Assert.Single(liveMidSnap.Rows, r => r.Symbol == mxSpread.Value).UnrealizedPnL);

        liveRunner.OnOrderEvent(CreateLiveFillEvent(txSpread, OrderSide.Sell, -9m, "L-TX-2", "F-TX-2"));
        liveRunner.OnOrderEvent(CreateLiveFillEvent(mxSpread, OrderSide.Sell, -9m, "L-MX-2", "F-MX-2"));

        var liveClosedSnap = liveRunner.CaptureSnapshot();
        Assert.Equal(250m, liveClosedSnap.Kpi.RealizedPnL);
        Assert.Equal(0m, liveClosedSnap.Kpi.UnrealizedPnL);
        Assert.Equal(200m, Assert.Single(liveClosedSnap.Rows, r => r.Symbol == txSpread.Value).RealizedPnL);
        Assert.Equal(50m, Assert.Single(liveClosedSnap.Rows, r => r.Symbol == mxSpread.Value).RealizedPnL);
    }

    private static QuoteTick CreateQuote(InstrumentId symbol, decimal bid, decimal ask, decimal bidSize, decimal askSize)
    {
        var ts = new UtcNanoseconds(1_700_000_000_000_000_000L);
        return new QuoteTick
        {
            InstrumentId = symbol,
            BidPrice = new Price(bid),
            BidSize = new Quantity(bidSize),
            AskPrice = new Price(ask),
            AskSize = new Quantity(askSize),
            Bids = [new OrderBookLevel(new Price(bid), new Quantity(bidSize))],
            Asks = [new OrderBookLevel(new Price(ask), new Quantity(askSize))],
            EventTimestamp = ts,
            ReceiveTimestamp = ts,
        };
    }

    private static OrderEvent CreateLiveFillEvent(
        InstrumentId symbol,
        OrderSide side,
        decimal price,
        string clientOrderId,
        string fillId)
    {
        var ts = new UtcNanoseconds(1_700_000_000_000_000_000L);
        CalendarSpreadSymbol.TryParse(symbol, out var spread, out _);
        var orderId = new OrderId($"ORD-{clientOrderId}");
        return new OrderEvent
        {
            Envelope = new EventEnvelope
            {
                EventId = EventId.New(),
                EventTimestampNs = ts.Value,
                ReceiveTimestampNs = ts.Value,
                Source = "test-live",
            },
            Kind = OrderEventKind.Filled,
            Order = new Order
            {
                OrderId = orderId,
                ClientOrderId = new ClientOrderId(clientOrderId),
                InstrumentId = symbol,
                Side = side,
                OrderType = OrderType.Limit,
                OriginalQuantity = new Quantity(1m),
                FilledQuantity = new Quantity(1m),
                LeavesQuantity = Quantity.Zero,
                ClosedQuantity = Quantity.Zero,
                LimitPrice = new Price(price),
                TimeInForce = TimeInForce.ImmediateOrCancel,
                Status = OrderStatus.Filled,
                StrategyId = new StrategyId("multi-prod-test"),
                AccountId = new AccountId("ACC-01"),
                CreatedTimestamp = ts,
                UpdatedTimestamp = ts,
                SecondLeg = new OrderSpreadLeg(
                    spread!.FarLeg,
                    side == OrderSide.Buy ? OrderSide.Sell : OrderSide.Buy),
            },
            Fill = new Fill
            {
                FillId = new FillId(fillId),
                OrderId = orderId,
                InstrumentId = symbol,
                Price = new Price(price),
                Quantity = new Quantity(1m),
                Side = side,
                Commission = Money.Zero,
                Currency = "TWD",
                EventTimestamp = ts,
                ReceiveTimestamp = ts,
            },
        };
    }

    private sealed class BuyOnceThenCloseOnTargetScannerStrategy : ScannerStrategyBase
    {
        private readonly HashSet<InstrumentId> _entered = [];
        private readonly HashSet<InstrumentId> _closed = [];

        public bool ShouldClose { get; set; }

        public override void OnQuote(InstrumentId symbol, QuoteTick quote)
        {
            if (!ShouldClose && _entered.Add(symbol))
            {
                Context.SubmitSpreadLimitOrder(symbol, OrderSide.Buy, quote.AskPrice.Value, 1, TimeInForce.ImmediateOrCancel, "enter");
                return;
            }

            if (ShouldClose && _entered.Contains(symbol) && _closed.Add(symbol))
            {
                Context.SubmitSpreadLimitOrder(symbol, OrderSide.Sell, quote.BidPrice.Value, 1, TimeInForce.ImmediateOrCancel, "exit");
            }
        }
    }

    private sealed class PassiveScannerStrategy : ScannerStrategyBase
    {
    }
}
