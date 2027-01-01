# Multi-Symbol Scanner Strategy Platform & TAIFEX Calendar Spread Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Preserve OwlTrader's existing MultiCharts single-symbol chart strategy workflow untouched while adding an extensible multi-symbol real-time scanner strategy platform (C# Roslyn hot-reload, live-quote Simulation + Live modes, Fubon multi-WebSocket sharding + native TAIFEX calendar spread orders, and a dedicated `策略中心` virtual-scroll UI workspace).

**Architecture:** Introduce a `StrategyKind` taxonomy (`ChartBar` vs `MultiSymbolScanner`) in `QuantTrading.Strategy` so the existing `RoslynStrategyLoader` and `StrategyCatalog` load both existing `StrategyBase` chart strategies and new event-driven `ScannerStrategyBase` multi-symbol strategies. Add parallel `ScannerStrategyLiveService` wired into the shared single-writer Trading Core (Risk, Execution, Portfolio, Kill Switch), upgrade `FubonNeoMarketDataClient` with a `≤300 subs/conn × 7` WebSocket shard pool and `FubonNeoOrderCodec` with native near/far calendar-spread encoding, and add a dedicated `策略中心` page in `charts-host` backed by throttled SSE projections and a 500+ row virtualized table.

**Tech Stack:** .NET 8 (C#), xUnit, Roslyn (`Microsoft.CodeAnalysis.CSharp`), ASP.NET Core minimal API + SSE (`QuantTrading.Charts`), Fubon Neo SDK (`QuantTrading.Adapters.Fubon`), TypeScript + Vite + Vitest + happy-dom (`charts-host`).

**Spec:** [docs/superpowers/specs/2027-01-01-multi-symbol-scanner-spread-design.md](file:///home/antigravity/KevinC1203/OwlTrader/docs/superpowers/specs/2027-01-01-multi-symbol-scanner-spread-design.md)

## Global Constraints

- **Architecture boundaries (`docs/ARCHITECTURE.md` §6):** `QuantTrading.Domain` has zero project references (no broker SDK types); `QuantTrading.Strategy` references only `Domain` and `Abstractions`; `QuantTrading.Adapters.Fubon` never becomes a dependency of `Domain`, `Core`, `Risk`, `Portfolio`, `Strategy`, or `Backtest`.
- **Financial precision (`ADR-003`):** All prices, spread quotes, quantities, fees, and realized/unrealized PnL must use `decimal` or domain `Price` / `Quantity` / `Money` (never `double`).
- **Single-writer Trading Core (`ADR-002`):** Broker/WebSocket callbacks normalize and enqueue only; authoritative order, fill, position, and account mutations occur on the Trading Core thread.
- **Governance gate (`AGENTS.md`, `REQ-002`, `REQ-007`):** Live TAIFEX calendar-spread order submission to Fubon must remain gated behind an explicit `EnableLiveCalendarSpreadOrders` flag (default `false`) until human approval changes `ADR-009` to `Accepted` and `REQ-014` to `Approved`. Simulation (`sim`) mode runs immediately without live submission.
- **Zero dependency churn:** Do not add, remove, or upgrade NuGet or npm packages.
- **Persistence (`ADR-006`):** Do not modify SQLite event journal tables/schema; persist scanner strategy configurations in `scanner-strategies.json` under the desktop settings root.
- **Existing workflow untouched:** Existing `StrategyBase`, `ChartStrategyLiveService`, `ChartLiveStrategyRunner`, `BacktestHub`, and the `圖表` page must keep all existing tests passing with zero behavioral regressions.
- **Test naming & CI gates:** Test names include requirement AC IDs where applicable (e.g. `REQ014_AC01_...`). Every C# project must pass `dotnet build -c Release -warnaserror /p:EnforceCodeStyleInBuild=true /p:EnableNETAnalyzers=true`. Every frontend edit must pass `npm test` and rebuild `src/QuantTrading.Desktop/charts-host/dist/` via `npm run build`.

## Review Focus

1. **Negative and zero spread prices (`Price <= 0`):** TAIFEX calendar spreads frequently quote at `0` or negative values (e.g. `-12.5`). Single-leg outright orders must still reject `LimitPrice <= 0`, while spread orders must validate, format (`"-12.5"`), match in `ScannerSimulatedMatcher`, and render cleanly without sign loss. *(Pinned in Task 2, Task 4, Task 6)*
2. **Reversed calendar spread leg order (Fubon `[8481722]`):** Submitting far month as leg 1 and near month as leg 2 causes Fubon back-office rejection `[8481722]`. Both `CalendarSpreadSymbol` domain validation and `FubonNeoOrderCodec` must reject `NearExpiry >= FarExpiry` locally before touching the SDK. *(Pinned in Task 2, Task 4)*
3. **WebSocket 300-subscription shard overflow & reconnect storm:** Subscribing 500 symbols × (`books` + `trades`) = 1,000 channels on one connection violates Fubon's 300-subscription cap, and tight-loop reconnecting triggers IP/account ban. `FubonNeoWebSocketPool` must strictly count `symbol × channel ≤ 300` per shard, fail fast above `7 × 300 = 2,100`, and back off exponentially on disconnect. *(Pinned in Task 5)*
4. **High-frequency quote flood & faulty user Roslyn script isolation:** 500 active symbols firing quotes must never stall the Trading Core or freeze WebView2 DOM, and an exception thrown inside a user-authored Roslyn scanner script (or a broken hot-reload edit) must fault only that scanner instance without crashing the host or affecting running chart strategies. *(Pinned in Task 3, Task 6, Task 9)*
5. **Kill Switch & per-strategy safety gates across Sim/Live:** Triggering global Kill Switch or clicking strategy `全平` must immediately stop new scanner order submission and cancel working orders; switching a scanner instance to `live` mode while `EnableLiveCalendarSpreadOrders == false` or without a connected broker/account must be rejected cleanly with an actionable message. *(Pinned in Task 6, Task 7, Task 10)*

---

## File Structure

### Governance Docs
- Create: `docs/decisions/ADR-009-multi-symbol-scanner-and-calendar-spreads.md` — Proposed ADR for `StrategyKind`, multi-WS sharding, and native TAIFEX calendar-spread orders.
- Modify: `docs/decisions/README.md` — Add `ADR-009` (Proposed) to the ADR index.
- Create: `docs/requirements/REQ-014-taifex-calendar-spread-scanner.md` — Proposed REQ with AC01–AC10 acceptance criteria for native calendar-spread orders and multi-symbol scanner execution.

### Domain & Execution
- Modify: `src/QuantTrading.Domain/MarketData.cs` — Add `OrderBookLevel` and optional 5-level `Bids`/`Asks` on `QuoteTick`.
- Modify: `src/QuantTrading.Domain/Orders.cs` — Add `OrderSpreadLeg`, optional `SecondLeg` + `IsSpreadOrder` on `OrderRequest` and `Order`, update `OrderRequestValidation.ValidateShape`.
- Create: `src/QuantTrading.Domain/CalendarSpreadSymbol.cs` — Broker-neutral calendar spread contract model + near-before-far expiry validator.
- Modify: `src/QuantTrading.Execution/OrderPreSubmitValidator.cs` — Validate calendar-spread orders (near < far, allowed TIF `Day`/`ImmediateOrCancel`, allow `<= 0` spread limit price) while keeping single-leg checks untouched.
- Create: `tests/QuantTrading.Domain.Tests/CalendarSpreadDomainTests.cs`
- Create: `tests/QuantTrading.Execution.Tests/CalendarSpreadOrderValidationTests.cs`

### Strategy Platform & Roslyn Hot-Reload
- Create: `src/QuantTrading.Strategy/StrategyKind.cs` — `StrategyKind` enum (`ChartBar`, `MultiSymbolScanner`).
- Create: `src/QuantTrading.Strategy/ScannerStrategyContracts.cs` — `ScannerColumnDefinition`, `ScannerSignalState`, `ScannerSymbolPosition`, `ScannerRowUpdate`, `IScannerStrategyContext`.
- Create: `src/QuantTrading.Strategy/ScannerStrategyBase.cs` — Abstract base class for multi-symbol real-time scanner strategies.
- Create: `src/QuantTrading.Strategy/BuiltIn/CalendarSpreadScannerStrategy.cs` — Built-in / starter TAIFEX calendar-spread scanner strategy.
- Modify: `src/QuantTrading.Strategy/Roslyn/RoslynStrategyLoader.cs` — Discover both `StrategyBase` (`ChartBar`) and `ScannerStrategyBase` (`MultiSymbolScanner`), add `CreateScannerInstance`, add `QuantTrading.Domain`/`QuantTrading.Abstractions` refs and global usings.
- Modify: `src/QuantTrading.Strategy/StrategyCatalog.cs` — Tag entries with `StrategyKind`, register built-in `CalendarSpreadScannerStrategy`, add `EntriesByKind` and `CreateScanner`.
- Create: `tests/QuantTrading.Strategy.Tests/ScannerStrategyRoslynTests.cs`

### Fubon Adapter (5-Level Depth, Native Spread Orders, Multi-WS Shard Pool)
- Modify: `src/QuantTrading.Adapters.Fubon/FubonNeoBooksMessageParser.cs` — Populate `QuoteTick.Bids`/`Asks` (up to 5 levels) in `ParseBooksMessage`.
- Modify: `src/QuantTrading.Adapters.Fubon/FubonNeoOrderCodec.cs` — Encode native calendar-spread `FutOptOrder` (`buySell2`, `symbol2`, near-month-first validation, negative/zero price preservation, `ROD`/`IOC` check, approval gate).
- Create: `src/QuantTrading.Adapters.Fubon/IFubonFutOptWebSocketClient.cs` — Thin testable interface wrapping `FugleWebsocketFutOptClient` for unit testing sharding/reconnect without live network.
- Create: `src/QuantTrading.Adapters.Fubon/FubonNeoWebSocketPool.cs` — Up to 7 connections × ≤300 subscriptions (`symbol × channel`), health snapshots, exponential backoff reconnect, liveness watchdog.
- Modify: `src/QuantTrading.Adapters.Fubon/FubonNeoMarketDataClient.cs` — Delegate subscriptions to `FubonNeoWebSocketPool` and expose `GetPoolHealth()`.
- Create: `tests/QuantTrading.Adapters.Fubon.Tests/FubonNeoSpreadOrderCodecTests.cs`
- Create: `tests/QuantTrading.Adapters.Fubon.Tests/FubonNeoWebSocketPoolTests.cs`

### Scanner Runtime, Simulation Matcher, Projection & HTTP/SSE Host
- Create: `src/QuantTrading.Charts/Scanner/ScannerStrategyModels.cs` — Persisted config DTOs, KPI summary, row snapshot, depth detail, SSE event DTOs.
- Create: `src/QuantTrading.Charts/Scanner/ScannerStrategyStore.cs` — Atomic JSON persistence (`scanner-strategies.json`).
- Create: `src/QuantTrading.Charts/Scanner/ScannerSimulatedMatcher.cs` — Live-quote simulated spread order matcher (`IOC` & resting `ROD`, `decimal` PnL & per-symbol positions).
- Create: `src/QuantTrading.Charts/Scanner/ScannerStrategyRunner.cs` — Single strategy instance runner (exception isolation, universe quotes/trades cache, timer loop, throttled projection buffer).
- Create: `src/QuantTrading.Charts/Scanner/ScannerStrategyLiveService.cs` — Orchestrates scanner instances, universe resolution from catalog, WS subscriptions, Sim/Live routing, Kill Switch hook, SSE stream hub.
- Modify: `src/QuantTrading.Charts/ChartHostFactory.cs` — Wire `ScannerStrategyStore` and `ScannerStrategyLiveService`.
- Modify: `src/QuantTrading.Charts/ChartLoopbackHost.cs` — Mount `/api/scanner/*` REST + SSE endpoints and extend `/api/chart/strategy-scripts` with `kind` template support.
- Create: `tests/QuantTrading.Charts.Tests/ScannerSimulatedMatcherTests.cs`
- Create: `tests/QuantTrading.Charts.Tests/ScannerStrategyLiveServiceTests.cs`
- Create: `tests/QuantTrading.Charts.Tests/ChartLoopbackHostScannerApiTests.cs`

### Desktop WebView2 UI (`charts-host`)
- Modify: `src/QuantTrading.Desktop/charts-host/index.html` — Add `策略中心` top-nav button and `#page-scanner` section.
- Modify: `src/QuantTrading.Desktop/charts-host/src/main.ts` — Wire `'scanner'` `PageId` to `renderScannerHub`.
- Create: `src/QuantTrading.Desktop/charts-host/src/scannerApi.ts` — Typed REST + SSE client for `/api/scanner/*`.
- Create: `src/QuantTrading.Desktop/charts-host/src/scannerVirtualTable.ts` — Virtual-scroll 500+ row real-time table with fixed header, filtering, sorting, and dynamic strategy custom columns.
- Create: `src/QuantTrading.Desktop/charts-host/src/scannerUniverseModal.ts` — Universe picker modal with live WS subscription/shard budget calculator.
- Create: `src/QuantTrading.Desktop/charts-host/src/scannerHubPage.ts` — Full `策略中心` workspace (sidebar list, header controls, KPI bar, virtual table, 5-level depth + orders/logs drawer).
- Modify: `src/QuantTrading.Desktop/charts-host/src/strategyScriptModal.ts` — Add script kind template picker (`ChartBar` vs `MultiSymbolScanner`).
- Modify: `src/QuantTrading.Desktop/charts-host/src/shell.css` — Styling for `策略中心` layout, Sim/Live badges, virtual table, and depth drawer.
- Create: `src/QuantTrading.Desktop/charts-host/src/scannerVirtualTable.test.ts`
- Create: `src/QuantTrading.Desktop/charts-host/src/scannerHubPage.dom.test.ts`
- Modify: `src/QuantTrading.Desktop/charts-host/src/shellLayout.test.ts` — Assert `策略中心` nav button & page container while keeping all existing assertions intact.
- Rebuild: `src/QuantTrading.Desktop/charts-host/dist/**`

---

## Tasks

### Task 1: Governance Docs — Proposed ADR-009 and REQ-014

**Files:**
- Create: `docs/decisions/ADR-009-multi-symbol-scanner-and-calendar-spreads.md`
- Modify: `docs/decisions/README.md:20-31`
- Create: `docs/requirements/REQ-014-taifex-calendar-spread-scanner.md`

**Interfaces:**
- Consumes: `docs/decisions/ADR-TEMPLATE.md`, `docs/requirements/REQ-002-order-management.md`
- Produces: Proposed `ADR-009` and `REQ-014` AC IDs (`REQ014_AC01`..`REQ014_AC10`) referenced by tests in Tasks 2–10.

- [ ] **Step 1: Draft `ADR-009` (Status: Proposed)**

Create `docs/decisions/ADR-009-multi-symbol-scanner-and-calendar-spreads.md` following `ADR-TEMPLATE.md` covering: Status (`Proposed`), Context (MultiCharts single-symbol limitation vs hundreds of TAIFEX calendar spreads), Decision (parallel `StrategyKind`, `ScannerStrategyBase`, multi-WS shard pool ≤300×7, native near-before-far spread orders gated by approval flag), Alternatives Rejected (Approach B & C), Consequences & Revisit Triggers.

- [ ] **Step 2: Register `ADR-009` in `docs/decisions/README.md`**

Add row `| ADR-009 | 多標的即時掃描策略與期交所跨月價差委託 | Proposed | [ADR-009-multi-symbol-scanner-and-calendar-spreads.md](ADR-009-multi-symbol-scanner-and-calendar-spreads.md) |` to the index table.

- [ ] **Step 3: Draft `REQ-014` (Status: Proposed)**

Create `docs/requirements/REQ-014-taifex-calendar-spread-scanner.md` defining acceptance criteria `REQ014_AC01` through `REQ014_AC10`:
- `AC01`: Native calendar spread domain model enforces `NearExpiry < FarExpiry` and allows `<= 0` spread limit prices while single-leg orders remain unchanged.
- `AC02`: `StrategyKind` + Roslyn hot-reload loads both `ChartBar` and `MultiSymbolScanner` scripts without breaking existing chart strategies.
- `AC03`: Fubon `FutOptOrder` calendar spread encoding maps leg 1 = near, leg 2 = far, preserves `0`/negative price, enforces `ROD`/`IOC`, and rejects live submission when `EnableLiveCalendarSpreadOrders == false`.
- `AC04`: `FubonNeoWebSocketPool` shards `symbol × channel ≤ 300` across at most `7` connections with exponential backoff reconnect and health reporting.
- `AC05`: `ScannerSimulatedMatcher` matches `IOC` and resting `ROD` spread orders against live top-of-book (including negative/zero prices) using `decimal` accounting.
- `AC06`: Per-strategy exception isolation prevents a faulty Roslyn scanner script from crashing Trading Core or chart strategies.
- `AC07`: Kill Switch and per-strategy flatten cancel working scanner orders and block new submissions.
- `AC08`: Throttled SSE projection and virtualized UI table render 500+ rows without unbounded DOM growth.
- `AC09`: Universe picker computes exact `symbols × channels` and shard count before start.
- `AC10`: Existing `ChartStrategyLiveService`, `StrategyBase`, and `圖表` page behavior remains 100% intact.

- [ ] **Step 4: Commit**

```bash
git add docs/decisions/ADR-009-multi-symbol-scanner-and-calendar-spreads.md docs/decisions/README.md docs/requirements/REQ-014-taifex-calendar-spread-scanner.md
git commit -m "docs: propose ADR-009 and REQ-014 for multi-symbol scanner and calendar spreads"
```

---

### Task 2: Domain 5-Level QuoteTick, Calendar Spread Symbol & Spread Order Validation

**Files:**
- Modify: `src/QuantTrading.Domain/MarketData.cs:12-32`
- Modify: `src/QuantTrading.Domain/Orders.cs:4-99`
- Create: `src/QuantTrading.Domain/CalendarSpreadSymbol.cs`
- Modify: `src/QuantTrading.Execution/OrderPreSubmitValidator.cs:9-67`
- Test: `tests/QuantTrading.Domain.Tests/CalendarSpreadDomainTests.cs`
- Test: `tests/QuantTrading.Execution.Tests/CalendarSpreadOrderValidationTests.cs`

**Interfaces:**
- Consumes: `QuantTrading.Domain.InstrumentId`, `Price`, `Quantity`, `OrderRequest`, `Order`
- Produces:
  - `public readonly record struct OrderBookLevel(Price Price, Quantity Size);`
  - `QuoteTick.Bids` (`IReadOnlyList<OrderBookLevel>?`), `QuoteTick.Asks` (`IReadOnlyList<OrderBookLevel>?`)
  - `public sealed record OrderSpreadLeg(InstrumentId InstrumentId, OrderSide Side);`
  - `OrderRequest.SecondLeg`, `OrderRequest.IsSpreadOrder`, `Order.SecondLeg`, `Order.IsSpreadOrder`
  - `public sealed record CalendarSpreadSymbol(InstrumentId SpreadId, string ProductRoot, InstrumentId NearLeg, string NearExpiryYyyyMm, InstrumentId FarLeg, string FarExpiryYyyyMm)` with `public static bool TryParse(InstrumentId spreadId, out CalendarSpreadSymbol? parsed, out string error)` and `public static CalendarSpreadSymbol CreateValidated(InstrumentId spreadId, InstrumentId nearLeg, string nearExpiryYyyyMm, InstrumentId farLeg, string farExpiryYyyyMm)`

- [ ] **Step 1: Write failing Domain & Execution tests (covering Review Focus #1 and #2)**

Create `tests/QuantTrading.Domain.Tests/CalendarSpreadDomainTests.cs` and `tests/QuantTrading.Execution.Tests/CalendarSpreadOrderValidationTests.cs`:

```csharp
[Fact]
public void REQ014_AC01_CalendarSpreadSymbol_ParsesNearBeforeFar_AndRejectsReversedMonths()
{
    Assert.True(CalendarSpreadSymbol.TryParse(new InstrumentId("TXF202607/202608"), out var spread, out var err));
    Assert.NotNull(spread);
    Assert.Equal("TXF", spread!.ProductRoot);
    Assert.Equal("TXF202607", spread.NearLeg.Value);
    Assert.Equal("TXF202608", spread.FarLeg.Value);

    Assert.False(CalendarSpreadSymbol.TryParse(new InstrumentId("TXF202608/202607"), out _, out err));
    Assert.Contains("near", err, StringComparison.OrdinalIgnoreCase);

    Assert.False(CalendarSpreadSymbol.TryParse(new InstrumentId("TXF202607/202607"), out _, out _));
}

[Fact]
public void REQ014_AC01_QuoteTick_SupportsOptionalFiveLevelDepth()
{
    var levels = Enumerable.Range(1, 5)
        .Select(i => new OrderBookLevel(new Price(-10m - i), new Quantity(i)))
        .ToList();
    var tick = new QuoteTick
    {
        InstrumentId = new InstrumentId("TXF202607/202608"),
        BidPrice = new Price(-11m),
        AskPrice = new Price(-10m),
        BidSize = new Quantity(1m),
        AskSize = new Quantity(2m),
        Bids = levels,
        Asks = levels,
        EventTimestamp = new UtcNanoseconds(1),
        ReceiveTimestamp = new UtcNanoseconds(1),
    };
    Assert.Equal(5, tick.Bids!.Count);
    Assert.Equal(-11m, tick.Bids[0].Price.Value);
}
```

And in `CalendarSpreadOrderValidationTests.cs`:

```csharp
[Theory]
[InlineData(-12.5)]
[InlineData(0)]
[InlineData(5.5)]
public void REQ014_AC01_SpreadLimitOrder_AllowsZeroAndNegativePrice_WithRodOrIoc(decimal price)
{
    var req = CreateSpreadRequest(limitPrice: price, tif: TimeInForce.ImmediateOrCancel, near: "TXF202607", far: "TXF202608");
    Assert.True(OrderPreSubmitValidator.TryValidate(req, out _, out _));
}

[Fact]
public void REQ014_AC01_SpreadOrder_RejectsReversedLegOrder_AndRejectsFok()
{
    var reversed = CreateSpreadRequest(limitPrice: -5m, tif: TimeInForce.ImmediateOrCancel, near: "TXF202608", far: "TXF202607");
    Assert.False(OrderPreSubmitValidator.TryValidate(reversed, out var code1, out _));
    Assert.Equal("REQ014_SPREAD_LEG_ORDER", code1);

    var fok = CreateSpreadRequest(limitPrice: -5m, tif: TimeInForce.FillOrKill, near: "TXF202607", far: "TXF202608");
    Assert.False(OrderPreSubmitValidator.TryValidate(fok, out var code2, out _));
    Assert.Equal("REQ014_SPREAD_TIF", code2);
}

[Fact]
public void REQ014_AC01_SingleLegLimitOrder_StillRejectsNonPositivePrice()
{
    var single = CreateSingleLegRequest(limitPrice: -5m);
    Assert.False(OrderPreSubmitValidator.TryValidate(single, out var code, out _));
    Assert.Equal("SHAPE", code);
}
```

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests/QuantTrading.Domain.Tests/QuantTrading.Domain.Tests.csproj tests/QuantTrading.Execution.Tests/QuantTrading.Execution.Tests.csproj -c Release --filter "REQ014_AC01"`  
Expected: FAIL (types `OrderBookLevel`, `CalendarSpreadSymbol`, `OrderSpreadLeg`, `SecondLeg` do not exist).

- [ ] **Step 3: Implement Domain & Execution changes**

1. In `src/QuantTrading.Domain/MarketData.cs`: add `OrderBookLevel(Price Price, Quantity Size)` and optional `Bids`/`Asks` on `QuoteTick`.
2. In `src/QuantTrading.Domain/Orders.cs`: add `OrderSpreadLeg(InstrumentId InstrumentId, OrderSide Side)`, optional `SecondLeg` + `IsSpreadOrder` on `OrderRequest` and `Order`. In `OrderRequestValidation.ValidateShape`: reject `LimitPrice <= 0` for non-spread limit orders (`!request.IsSpreadOrder && request.LimitPrice.Value.Value <= 0m`), allow `<= 0` for spread limit orders, and require `SecondLeg.Side != OrderSide.Unknown` and `SecondLeg.Side != request.Side` when `IsSpreadOrder`.
3. Create `src/QuantTrading.Domain/CalendarSpreadSymbol.cs` supporting `<ROOT><YYYYMM>/<YYYYMM>` parsing with strict `nearExpiry < farExpiry` comparison.
4. In `src/QuantTrading.Execution/OrderPreSubmitValidator.cs`: when `request.IsSpreadOrder`:
   - Reject `TimeInForce` other than `Day` or `ImmediateOrCancel` with `REQ014_SPREAD_TIF`.
   - Validate leg 1 expiry `<` leg 2 expiry using `CalendarSpreadSymbol` / YYYYMM extraction; reject with `REQ014_SPREAD_LEG_ORDER` if reversed or equal.
   - Skip single-leg outright `priceLimits` positive-price rejection while preserving tick alignment where configured.

- [ ] **Step 4: Run Domain & Execution tests + analyzer build**

Run: `dotnet test tests/QuantTrading.Domain.Tests/QuantTrading.Domain.Tests.csproj tests/QuantTrading.Execution.Tests/QuantTrading.Execution.Tests.csproj -c Release && dotnet build src/QuantTrading.Execution/QuantTrading.Execution.csproj -c Release -warnaserror /p:EnforceCodeStyleInBuild=true /p:EnableNETAnalyzers=true`  
Expected: All existing + new tests PASS, 0 warnings / 0 errors.

- [ ] **Step 5: Commit**

```bash
git add src/QuantTrading.Domain/ src/QuantTrading.Execution/ tests/QuantTrading.Domain.Tests/ tests/QuantTrading.Execution.Tests/
git commit -m "feat(domain,execution): add 5-level QuoteTick depth and calendar spread order contract"
```

---

### Task 3: `StrategyKind`, `ScannerStrategyBase`, Built-In Spread Strategy & Unified Roslyn Loader

**Files:**
- Create: `src/QuantTrading.Strategy/StrategyKind.cs`
- Create: `src/QuantTrading.Strategy/ScannerStrategyContracts.cs`
- Create: `src/QuantTrading.Strategy/ScannerStrategyBase.cs`
- Create: `src/QuantTrading.Strategy/BuiltIn/CalendarSpreadScannerStrategy.cs`
- Modify: `src/QuantTrading.Strategy/Roslyn/RoslynStrategyLoader.cs:20-260`
- Modify: `src/QuantTrading.Strategy/StrategyCatalog.cs:7-98`
- Test: `tests/QuantTrading.Strategy.Tests/ScannerStrategyRoslynTests.cs`

**Interfaces:**
- Consumes: `QuantTrading.Domain` (`InstrumentId`, `QuoteTick`, `TradeTick`, `OrderEvent`, `Order`, `OrderSide`, `TimeInForce`, `UtcNanoseconds`), `QuantTrading.Abstractions` (`IClock`, `StrategyLogLevel`), `StrategyParameterDiscovery`, `StrategyAttribute`.
- Produces:
  - `public enum StrategyKind { ChartBar = 0, MultiSymbolScanner = 1 }`
  - `public sealed record ScannerColumnDefinition(string Key, string Label, string Align = "right");`
  - `public enum ScannerSignalState { Idle = 0, Watching = 1, Triggered = 2, Working = 3, InPosition = 4, Faulted = 5 }`
  - `public sealed record ScannerSymbolPosition(int NetQuantity, decimal AvgEntryPrice, decimal RealizedPnL, decimal UnrealizedPnL);`
  - `public interface IScannerStrategyContext` (methods: `Universe`, `Clock`, `GetLatestQuote`, `GetLatestTrade`, `GetPosition`, `GetWorkingOrders`, `SubmitSpreadLimitOrder`, `SubmitSingleLimitOrder`, `CancelOrder`, `SetRowState`, `Log`)
  - `public abstract class ScannerStrategyBase` (virtual methods: `DeclareColumns`, `OnStart`, `OnQuote`, `OnTrade`, `OnOrderEvent`, `OnTimer`, `OnStop`; internal `BindParameters`)
  - `LoadedStrategyType` & `StrategyCatalogEntry` with `StrategyKind Kind = StrategyKind.ChartBar`
  - `RoslynStrategyLoader.CreateScannerInstance(LoadedStrategyType type) : ScannerStrategyBase?`
  - `StrategyCatalog.EntriesByKind(StrategyKind kind)` & `StrategyCatalog.CreateScanner(string strategyId, IReadOnlyDictionary<string, string> parameters) : ScannerStrategyBase?`

- [ ] **Step 1: Write failing Roslyn & Catalog tests (covering Review Focus #4 — broken script compile isolation)**

Create `tests/QuantTrading.Strategy.Tests/ScannerStrategyRoslynTests.cs`:

```csharp
[Fact]
public void REQ014_AC02_RoslynLoader_DiscoversBothChartBarAndScannerStrategiesInSameDirectory()
{
    using var dir = new TempDir();
    File.WriteAllText(Path.Combine(dir.Path, "MyChart.cs"), ValidChartStrategySource);
    File.WriteAllText(Path.Combine(dir.Path, "MySpread.cs"), ValidScannerStrategySource);
    var catalog = new StrategyCatalog(new RoslynStrategyLoader(dir.Path));
    catalog.Refresh();

    Assert.Contains(catalog.EntriesByKind(StrategyKind.ChartBar), e => e.Id == "my-chart");
    Assert.Contains(catalog.EntriesByKind(StrategyKind.MultiSymbolScanner), e => e.Id == "my-spread");
    Assert.DoesNotContain(catalog.EntriesByKind(StrategyKind.ChartBar), e => e.Id == "my-spread");

    var instance = catalog.CreateScanner("my-spread", new Dictionary<string, string> { ["MaxSpreadWidth"] = "2.5" });
    Assert.NotNull(instance);
    Assert.NotEmpty(instance!.DeclareColumns());
}

[Fact]
public void REQ014_AC02_BrokenScannerScript_ReturnsDiagnosticsWithoutBreakingOtherScripts()
{
    using var dir = new TempDir();
    File.WriteAllText(Path.Combine(dir.Path, "GoodSpread.cs"), ValidScannerStrategySource);
    File.WriteAllText(Path.Combine(dir.Path, "Broken.cs"), "public class Broken : ScannerStrategyBase { this is invalid syntax }");
    var loader = new RoslynStrategyLoader(dir.Path);

    var compileResult = loader.CompileFile(Path.Combine(dir.Path, "Broken.cs"));
    Assert.False(compileResult.Success);
    Assert.NotEmpty(compileResult.Diagnostics);

    var loaded = loader.LoadAllFromDirectory();
    Assert.Contains(loaded, t => t.StrategyId == "my-spread" && t.Kind == StrategyKind.MultiSymbolScanner);
}

[Fact]
public void REQ014_AC02_BuiltInCalendarSpreadScannerStrategy_TriggersAndDeclaresColumns()
{
    var strategy = new CalendarSpreadScannerStrategy();
    strategy.BindParameters(new Dictionary<string, string> { ["EntryBidThreshold"] = "-10", ["OrderLots"] = "1" });
    Assert.Contains(strategy.DeclareColumns(), c => c.Key == "spreadWidth");
    // Feed QuoteTick with AskPrice = -11 <= -10 via fake IScannerStrategyContext and verify SubmitSpreadLimitOrder called once.
}
```

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests/QuantTrading.Strategy.Tests/QuantTrading.Strategy.Tests.csproj -c Release --filter "REQ014_AC02"`  
Expected: FAIL (`StrategyKind`, `ScannerStrategyBase`, `CalendarSpreadScannerStrategy` undefined).

- [ ] **Step 3: Implement `StrategyKind`, `ScannerStrategyBase`, built-in strategy, and Roslyn/Catalog updates**

1. Create `StrategyKind.cs`, `ScannerStrategyContracts.cs`, and `ScannerStrategyBase.cs` in `src/QuantTrading.Strategy/`.
2. Create `src/QuantTrading.Strategy/BuiltIn/CalendarSpreadScannerStrategy.cs` with `[Strategy("calendar-spread-scanner", "跨月價差掃描（範本）", "...")]` and `[StrategyParameter]` properties (`EntryBidThreshold`, `ExitAskThreshold`, `MaxSpreadWidth`, `OrderLots`, `MaxOpenSymbols`) using `decimal` for all price/threshold math.
3. Update `RoslynStrategyLoader.cs`:
   - Add `StrategyKind Kind = StrategyKind.ChartBar` to `LoadedStrategyType`.
   - Recognize both `StrategyBase` (`ChartBar`) and `ScannerStrategyBase` (`MultiSymbolScanner`) in `DiscoverTypes`.
   - Add `CreateScannerInstance(LoadedStrategyType type)`.
   - Add `QuantTrading.Abstractions` to `ReferencePaths()` and `global using QuantTrading.Domain; global using QuantTrading.Abstractions;` to `BuildSyntaxTrees`.
4. Update `StrategyCatalog.cs`: add `StrategyKind Kind = StrategyKind.ChartBar` to `StrategyCatalogEntry`, register built-in `CalendarSpreadScannerStrategy`, add `EntriesByKind(StrategyKind)` and `CreateScanner(...)`. Keep `Create(...)` for `StrategyBase` 100% backward compatible.

- [ ] **Step 4: Run Strategy tests + analyzer build**

Run: `dotnet test tests/QuantTrading.Strategy.Tests/QuantTrading.Strategy.Tests.csproj -c Release && dotnet build src/QuantTrading.Strategy/QuantTrading.Strategy.csproj -c Release -warnaserror /p:EnforceCodeStyleInBuild=true /p:EnableNETAnalyzers=true`  
Expected: All existing + new tests PASS, 0 warnings / 0 errors.

- [ ] **Step 5: Commit**

```bash
git add src/QuantTrading.Strategy/ tests/QuantTrading.Strategy.Tests/
git commit -m "feat(strategy): add StrategyKind, ScannerStrategyBase, and Roslyn multi-kind loading"
```

---

### Task 4: Fubon Native Calendar Spread Order Codec, Report Mapping & 5-Level Depth Parser

**Files:**
- Modify: `src/QuantTrading.Adapters.Fubon/FubonNeoBooksMessageParser.cs:81-226`
- Modify: `src/QuantTrading.Adapters.Fubon/FubonNeoOrderCodec.cs:11-116`
- Modify: `src/QuantTrading.Adapters.Fubon/FubonNeoFillCodec.cs`
- Modify: `src/QuantTrading.Adapters.Fubon/FubonNeoExecutionClient.cs`
- Test: `tests/QuantTrading.Adapters.Fubon.Tests/FubonNeoSpreadOrderCodecTests.cs`

**Interfaces:**
- Consumes: `Order.SecondLeg`, `CalendarSpreadSymbol`, `OrderBookLevel`, `QuoteTick.Bids`/`Asks`
- Produces:
  - `FubonNeoBooksMessageParser.ParseBooksMessage` populating `QuoteTick.Bids` and `QuoteTick.Asks` (up to 5 levels, preserving `0`/negative spread prices)
  - `FubonNeoOrderCodec.ToFutOptOrder(DomainOrder order, FutOptFunctions futOpt, IInstrumentSpecificationSource? specifications, Func<DateTime> taipeiClock, bool allowCalendarSpreadOrders = false)`
  - `FubonNeoFillCodec` / `FubonNeoExecutionClient` preserving `ClientOrderId` / spread `InstrumentId` correlation when Fubon reports include `symbolLeg2` / `expiryDateLeg2` / `buySellLeg2`

- [ ] **Step 1: Write failing Fubon codec, report & parser tests (covering Review Focus #1 and #2)**

Create `tests/QuantTrading.Adapters.Fubon.Tests/FubonNeoSpreadOrderCodecTests.cs`:

```csharp
[Fact]
public void REQ014_AC03_ToFutOptOrder_EncodesNearAndFarLegs_WithNegativeSpreadPrice_WhenApproved()
{
    var order = CreateSpreadDomainOrder("TXF202607/202608", "TXF202607", OrderSide.Buy, "TXF202608", OrderSide.Sell, limitPrice: -12m, tif: TimeInForce.ImmediateOrCancel);
    var result = FubonNeoOrderCodec.ToFutOptOrder(order, stubFutOpt, specs, DayClock, allowCalendarSpreadOrders: true);

    Assert.Equal(BsAction.Buy, result.buySell);
    Assert.Equal("TXFG6", result.symbol);
    Assert.Equal(BsAction.Sell, result.buySell2);
    Assert.Equal("TXFH6", result.symbol2);
    Assert.Equal("-12", result.price);
    Assert.Equal(FubonNeo.Sdk.TimeInForce.Ioc, result.timeInForce);
}

[Fact]
public void REQ014_AC03_ToFutOptOrder_RejectsSpread_WhenApprovalGateIsFalse_OrLegsReversed()
{
    var order = CreateSpreadDomainOrder("TXF202607/202608", "TXF202607", OrderSide.Buy, "TXF202608", OrderSide.Sell, limitPrice: 0m, tif: TimeInForce.Day);
    Assert.Throws<InvalidOperationException>(() =>
        FubonNeoOrderCodec.ToFutOptOrder(order, stubFutOpt, specs, DayClock, allowCalendarSpreadOrders: false));

    var reversed = CreateSpreadDomainOrder("TXF202608/202607", "TXF202608", OrderSide.Buy, "TXF202607", OrderSide.Sell, limitPrice: -5m, tif: TimeInForce.Day);
    Assert.Throws<InvalidOperationException>(() =>
        FubonNeoOrderCodec.ToFutOptOrder(reversed, stubFutOpt, specs, DayClock, allowCalendarSpreadOrders: true));
}

[Fact]
public void REQ014_AC03_ParseBooksMessage_PopulatesFiveLevelsIncludingNegativeSpreadPrices()
{
    var json = """{"event":"data","data":{"symbol":"TXFG6/H6","bids":[{"price":-12,"size":5},{"price":-13,"size":9}],"asks":[{"price":-11,"size":4},{"price":-10,"size":7}],"time":1700000000000000}}""";
    var events = FubonNeoBooksMessageParser.ParseBooksMessage(json, null, () => new UtcNanoseconds(1));
    var q = Assert.Single(events).Quote;
    Assert.Equal(-12m, q.BidPrice.Value);
    Assert.Equal(-11m, q.AskPrice.Value);
    Assert.Equal(2, q.Bids!.Count);
    Assert.Equal(-13m, q.Bids[1].Price.Value);
}

[Fact]
public void REQ014_AC03_SpreadExecutionReport_WithLeg2Fields_CorrelatesToOriginalSpreadOrder()
{
    // Verify a Fubon fill/order callback carrying symbolLeg2/expiryDateLeg2/buySellLeg2 maps back to the tracked spread OrderId & InstrumentId with negative/zero fill price preserved.
}
```

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests/QuantTrading.Adapters.Fubon.Tests/QuantTrading.Adapters.Fubon.Tests.csproj -c Release --filter "REQ014_AC03"`  
Expected: FAIL (`allowCalendarSpreadOrders` parameter missing; `QuoteTick.Bids` null).

- [ ] **Step 3: Implement parser 5-level population, codec calendar-spread encoding & leg-2 report correlation**

1. In `FubonNeoBooksMessageParser.ParseBooksMessage`: parse up to 5 bid/ask `OrderBookLevel` items (allowing negative/zero prices for spread contracts) and set `Bids` and `Asks` on `QuoteTick`.
2. In `FubonNeoOrderCodec.ToFutOptOrder`: add optional `bool allowCalendarSpreadOrders = false`. When `order.IsSpreadOrder`:
   - If `!allowCalendarSpreadOrders`, throw `InvalidOperationException("Live calendar spread orders require ADR-009 / REQ-014 approval (EnableLiveCalendarSpreadOrders=true).")`.
   - Validate leg 1 expiry `<` leg 2 expiry (reject reversed legs before touching SDK).
   - Reject `TimeInForce.FillOrKill` (calendar spreads accept `Day`/`ROD` and `ImmediateOrCancel`/`IOC`).
   - Resolve broker symbols for leg 1 and leg 2; pass `buySell2` and `symbol2` into `FutOptOrder` with `priceString` preserving `0` and negative values.
   - Keep single-leg path 100% unchanged.
3. In `FubonNeoFillCodec.cs` and `FubonNeoExecutionClient.cs`: thread `EnableLiveCalendarSpreadOrders` (default `false`) from connection options and correlate order/fill reports carrying `symbolLeg2`/`expiryDateLeg2` back to the submitted spread order by `ClientOrderId` / `VenueOrderId` without rejecting `<= 0` spread fill prices.

- [ ] **Step 4: Run Fubon adapter tests + analyzer build**

Run: `dotnet test tests/QuantTrading.Adapters.Fubon.Tests/QuantTrading.Adapters.Fubon.Tests.csproj -c Release && dotnet build src/QuantTrading.Adapters.Fubon/QuantTrading.Adapters.Fubon.csproj -c Release -warnaserror /p:EnforceCodeStyleInBuild=true /p:EnableNETAnalyzers=true`  
Expected: All existing + new tests PASS, 0 warnings / 0 errors.

- [ ] **Step 5: Commit**

```bash
git add src/QuantTrading.Adapters.Fubon/ tests/QuantTrading.Adapters.Fubon.Tests/
git commit -m "feat(fubon): populate 5-level QuoteTick depth and gated calendar spread order codec"
```

---

### Task 5: Fubon Multi-WebSocket Sharding Pool (`≤300` Subs/Conn × Max `7` Conns)

**Files:**
- Create: `src/QuantTrading.Adapters.Fubon/IFubonFutOptWebSocketClient.cs`
- Create: `src/QuantTrading.Adapters.Fubon/FubonNeoWebSocketPool.cs`
- Modify: `src/QuantTrading.Adapters.Fubon/FubonNeoMarketDataClient.cs:8-124`
- Test: `tests/QuantTrading.Adapters.Fubon.Tests/FubonNeoWebSocketPoolTests.cs`

**Interfaces:**
- Consumes: `FubonNeoSession`, `FubonNeoTradeMessageParser`, `FubonNeoBooksMessageParser`, `IDataClient`
- Produces:
  - `public sealed record FubonWebSocketShardHealth(int ShardIndex, string State, int SubscriptionCount, int MaxSubscriptions, DateTimeOffset? LastMessageUtc, int ReconnectCount);`
  - `public sealed record FubonWebSocketPoolHealth(int ActiveShards, int MaxShards, int TotalSubscriptions, int CapacitySubscriptions, IReadOnlyList<FubonWebSocketShardHealth> Shards);`
  - `public sealed class FubonNeoWebSocketPool : IAsyncDisposable` (`MaxShards = 7`, `MaxSubscriptionsPerShard = 300`, `SubscribeAsync`, `UnsubscribeAsync`, `ConnectAsync`, `DisconnectAsync`, `GetHealth()`)
  - `FubonNeoMarketDataClient.GetPoolHealth() : FubonWebSocketPoolHealth`

- [ ] **Step 1: Write failing WebSocket pool tests (covering Review Focus #3)**

Create `tests/QuantTrading.Adapters.Fubon.Tests/FubonNeoWebSocketPoolTests.cs`:

```csharp
[Fact]
public async Task REQ014_AC04_Pool_ShardsAcrossMultipleConnections_StrictlyUnder300PerShard()
{
    var factory = new FakeWsClientFactory();
    await using var pool = new FubonNeoWebSocketPool(factory.Create, _ => { }, maxSubscriptionsPerShard: 300, maxShards: 7);
    await pool.ConnectAsync(CancellationToken.None);

    // 400 symbols × 2 channels = 800 subscriptions -> must open exactly 3 shards (300, 300, 200)
    for (var i = 0; i < 400; i++)
    {
        await pool.SubscribeAsync($"SP{i:D4}", MarketDataType.Quote, afterHours: false, CancellationToken.None);
        await pool.SubscribeAsync($"SP{i:D4}", MarketDataType.Trade, afterHours: false, CancellationToken.None);
    }

    var health = pool.GetHealth();
    Assert.Equal(3, health.ActiveShards);
    Assert.Equal(800, health.TotalSubscriptions);
    Assert.All(health.Shards, s => Assert.InRange(s.SubscriptionCount, 1, 300));
}

[Fact]
public async Task REQ014_AC04_Pool_RejectsOverflowAboveMaxCapacity_AndBacksOffOnReconnect()
{
    var factory = new FakeWsClientFactory();
    await using var pool = new FubonNeoWebSocketPool(factory.Create, _ => { }, maxSubscriptionsPerShard: 2, maxShards: 2);
    await pool.ConnectAsync(CancellationToken.None);
    for (var i = 0; i < 4; i++)
        await pool.SubscribeAsync($"S{i}", MarketDataType.Quote, false, CancellationToken.None);

    await Assert.ThrowsAsync<InvalidOperationException>(() =>
        pool.SubscribeAsync("S4", MarketDataType.Quote, false, CancellationToken.None));

    // Verify reconnect backoff sequence: 1s, 2s, 4s, capped <= 30s
    Assert.Equal(TimeSpan.FromSeconds(1), FubonNeoWebSocketPool.ComputeReconnectDelay(1));
    Assert.Equal(TimeSpan.FromSeconds(2), FubonNeoWebSocketPool.ComputeReconnectDelay(2));
    Assert.Equal(TimeSpan.FromSeconds(30), FubonNeoWebSocketPool.ComputeReconnectDelay(10));
}

[Fact]
public async Task REQ014_AC04_Pool_DeduplicatesIdenticalSubscriptions()
{
    var factory = new FakeWsClientFactory();
    await using var pool = new FubonNeoWebSocketPool(factory.Create, _ => { });
    await pool.ConnectAsync(CancellationToken.None);
    await pool.SubscribeAsync("TXFG6/H6", MarketDataType.Quote, false, CancellationToken.None);
    await pool.SubscribeAsync("TXFG6/H6", MarketDataType.Quote, false, CancellationToken.None);
    Assert.Equal(1, pool.GetHealth().TotalSubscriptions);
}
```

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests/QuantTrading.Adapters.Fubon.Tests/QuantTrading.Adapters.Fubon.Tests.csproj -c Release --filter "REQ014_AC04"`  
Expected: FAIL (`FubonNeoWebSocketPool` undefined).

- [ ] **Step 3: Implement `IFubonFutOptWebSocketClient`, `FubonNeoWebSocketPool`, and integrate into `FubonNeoMarketDataClient`**

1. Create `IFubonFutOptWebSocketClient.cs` with a production wrapper around `FugleWebsocketFutOptClient` (retaining references to each created client before re-calling `_session.EnsureRealtime()` when opening shards 2..7 so previous shards stay alive and are cleanly disconnected on dispose).
2. Create `FubonNeoWebSocketPool.cs`:
   - Deduplicates `(brokerSymbol, dataType, afterHours)`.
   - Allocates subscriptions to the least-loaded shard with `< MaxSubscriptionsPerShard`; spawns a new shard up to `MaxShards = 7`; throws `InvalidOperationException` with exact counts if capacity (`MaxShards * MaxSubscriptionsPerShard`) would be exceeded.
   - Tracks `LastMessageUtc` per shard, handles disconnect notifications on a background reconnect worker with `ComputeReconnectDelay(attempt)` (`min(30s, 2^(attempt-1)s)`), and resubscribes only that shard's assigned keys on reconnect.
3. Update `FubonNeoMarketDataClient.cs` to use `FubonNeoWebSocketPool` and expose `GetPoolHealth()`.

- [ ] **Step 4: Run Fubon adapter tests + analyzer build**

Run: `dotnet test tests/QuantTrading.Adapters.Fubon.Tests/QuantTrading.Adapters.Fubon.Tests.csproj -c Release && dotnet build src/QuantTrading.Adapters.Fubon/QuantTrading.Adapters.Fubon.csproj -c Release -warnaserror /p:EnforceCodeStyleInBuild=true /p:EnableNETAnalyzers=true`  
Expected: PASS, 0 warnings / 0 errors.

- [ ] **Step 5: Commit**

```bash
git add src/QuantTrading.Adapters.Fubon/ tests/QuantTrading.Adapters.Fubon.Tests/
git commit -m "feat(fubon): add multi-WebSocket shard pool (<=300 subs/conn, max 7 conns)"
```

---

### Task 6: Scanner Models, Store, Simulated Spread Matcher & Fault-Isolated Runner

**Files:**
- Create: `src/QuantTrading.Charts/Scanner/ScannerStrategyModels.cs`
- Create: `src/QuantTrading.Charts/Scanner/ScannerStrategyStore.cs`
- Create: `src/QuantTrading.Charts/Scanner/ScannerSimulatedMatcher.cs`
- Create: `src/QuantTrading.Charts/Scanner/ScannerStrategyRunner.cs`
- Test: `tests/QuantTrading.Charts.Tests/ScannerSimulatedMatcherTests.cs`

**Interfaces:**
- Consumes: `ScannerStrategyBase`, `IScannerStrategyContext`, `CalendarSpreadSymbol`, `QuoteTick`, `TradeTick`, `OrderEvent`, `OrderRequest`, `Order`
- Produces:
  - `ScannerStrategyDocument`, `ScannerStrategyEntry`, `ScannerRiskLimitsDto`, `ScannerKpiSummaryDto`, `ScannerRowSnapshotDto`, `ScannerSymbolDetailDto`, `ScannerStreamPatchDto`
  - `ScannerStrategyStore` (`Load()`, `Save(ScannerStrategyDocument)`)
  - `ScannerSimulatedMatcher` (`SubmitOrder(OrderRequest, UtcNanoseconds) : OrderEvent`, `OnQuote(QuoteTick) : IReadOnlyList<OrderEvent>`, `CancelOrder(string clientOrderId, UtcNanoseconds) : OrderEvent?`, `CancelAll(UtcNanoseconds) : IReadOnlyList<OrderEvent>`, `GetPosition(InstrumentId) : ScannerSymbolPosition`, `GetWorkingOrders(InstrumentId) : IReadOnlyList<Order>`)
  - `ScannerStrategyRunner : IDisposable` (`Start(IReadOnlyList<InstrumentId> universe)`, `Stop()`, `OnQuote(QuoteTick)`, `OnTrade(TradeTick)`, `OnOrderEvent(OrderEvent)`, `OnTimerTick(UtcNanoseconds)`, `TriggerFlatten()`, `CaptureSnapshot()`, `ConsumeDirtyRows()`, `GetSymbolDetail(string symbol)`)

- [ ] **Step 1: Write failing matcher & runner tests (covering Review Focus #1, #4, #5)**

Create `tests/QuantTrading.Charts.Tests/ScannerSimulatedMatcherTests.cs`:

```csharp
[Fact]
public void REQ014_AC05_SimulatedMatcher_FillsIocAndRestingRod_AtNegativeSpreadPrices_WithDecimalPnL()
{
    var matcher = new ScannerSimulatedMatcher(pointValueTwd: 200m, feePerLotTwd: 50m);
    var sym = new InstrumentId("TXF202607/202608");
    matcher.OnQuote(MakeQuote(sym, bid: -12m, ask: -11m));

    // Buy IOC at -11 fills immediately against Ask=-11
    var buyEvt = matcher.SubmitOrder(MakeSpreadOrder(sym, OrderSide.Buy, -11m, 1, TimeInForce.ImmediateOrCancel, "C1"), Now(1));
    Assert.Equal(OrderStatus.Filled, buyEvt.Order.Status);
    Assert.Equal(1, matcher.GetPosition(sym).NetQuantity);
    Assert.Equal(-11m, matcher.GetPosition(sym).AvgEntryPrice);

    // Sell ROD at -9 rests until Bid reaches -9
    var sellEvt = matcher.SubmitOrder(MakeSpreadOrder(sym, OrderSide.Sell, -9m, 1, TimeInForce.Day, "C2"), Now(2));
    Assert.Equal(OrderStatus.Accepted, sellEvt.Order.Status);
    var fillEvts = matcher.OnQuote(MakeQuote(sym, bid: -9m, ask: -8m));
    Assert.Single(fillEvts, e => e.Order.Status == OrderStatus.Filled);

    var pos = matcher.GetPosition(sym);
    Assert.Equal(0, pos.NetQuantity);
    // (+2 points × 200) - (2 × 50 fee) = +300m
    Assert.Equal(300m, pos.RealizedPnL);
}

[Fact]
public void REQ014_AC06_Runner_IsolatesThrowingStrategyCallback_WithoutCrashingHost()
{
    var runner = CreateRunnerWith(new ThrowingOnQuoteScannerStrategy());
    runner.Start([new InstrumentId("TXF202607/202608")]);
    runner.OnQuote(MakeQuote(new InstrumentId("TXF202607/202608"), -12m, -11m));

    var snap = runner.CaptureSnapshot();
    Assert.Equal("Faulted", snap.State);
    Assert.Contains("boom", snap.LastError ?? string.Empty, StringComparison.OrdinalIgnoreCase);
}

[Fact]
public void REQ014_AC07_Runner_FlattenCancelsWorkingOrdersAndBlocksFurtherSubmissions()
{
    var runner = CreateRunnerWith(new RestingBidScannerStrategy());
    var sym = new InstrumentId("TXF202607/202608");
    runner.Start([sym]);
    runner.OnQuote(MakeQuote(sym, -12m, -11m));
    Assert.Equal(1, runner.CaptureSnapshot().Kpi.WorkingOrders);

    runner.TriggerFlatten();
    Assert.Equal(0, runner.CaptureSnapshot().Kpi.WorkingOrders);
    Assert.Equal("Stopped", runner.CaptureSnapshot().State);
}
```

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests/QuantTrading.Charts.Tests/QuantTrading.Charts.Tests.csproj -c Release --filter "REQ014_AC05|REQ014_AC06|REQ014_AC07"`  
Expected: FAIL (classes undefined).

- [ ] **Step 3: Implement models, store, simulated matcher, and fault-isolated runner**

1. Create `ScannerStrategyModels.cs` and `ScannerStrategyStore.cs` (atomic temp-file + move write to `scanner-strategies.json`).
2. Create `ScannerSimulatedMatcher.cs`:
   - `Buy` limit fills immediately when `ask <= limitPrice` (fills at `ask`); `Sell` limit fills immediately when `bid >= limitPrice` (fills at `bid`).
   - Unfilled `IOC` immediately transitions to `Canceled`; unfilled `Day` (`ROD`) rests in working orders and evaluates on every subsequent `OnQuote`.
   - All PnL, avg price, and fee calculations use `decimal` (`ADR-003`).
3. Create `ScannerStrategyRunner.cs`:
   - Wraps every strategy callback (`OnStart`, `OnQuote`, `OnTrade`, `OnOrderEvent`, `OnTimer`, `OnStop`) in `try/catch`; any exception transitions only this runner to `Faulted`, records `LastError`, cancels working orders in sim mode, and logs to `IRuntimeLogSink`.
   - Enforces per-strategy `ScannerRiskLimitsDto` (`MaxWorkingOrders`, `MaxTotalOpenLots`, `MaxOrdersPerSecond`, `MaxDailyLossTwd`) before forwarding orders to Sim matcher or Live Trading Core.
   - Maintains dirty-symbol set so `ConsumeDirtyRows()` returns only changed rows since last UI flush (250ms throttle).
   - Stores last 5-level `QuoteTick` and bounded ring buffer (last 100 symbol events/logs) for `GetSymbolDetail(symbol)`.

- [ ] **Step 4: Run tests + analyzer build**

Run: `dotnet test tests/QuantTrading.Charts.Tests/QuantTrading.Charts.Tests.csproj -c Release --filter "REQ014_AC05|REQ014_AC06|REQ014_AC07" && dotnet build src/QuantTrading.Charts/QuantTrading.Charts.csproj -c Release -warnaserror /p:EnforceCodeStyleInBuild=true /p:EnableNETAnalyzers=true`  
Expected: PASS, 0 warnings / 0 errors.

- [ ] **Step 5: Commit**

```bash
git add src/QuantTrading.Charts/Scanner/ tests/QuantTrading.Charts.Tests/ScannerSimulatedMatcherTests.cs
git commit -m "feat(charts): add scanner models, JSON store, simulated spread matcher, and isolated runner"
```

---

### Task 7: `ScannerStrategyLiveService` & `/api/scanner/*` REST + SSE Host Endpoints

**Files:**
- Create: `src/QuantTrading.Charts/Scanner/ScannerStrategyLiveService.cs`
- Modify: `src/QuantTrading.Charts/ChartHostFactory.cs`
- Modify: `src/QuantTrading.Charts/ChartLoopbackHost.cs`
- Test: `tests/QuantTrading.Charts.Tests/ScannerStrategyLiveServiceTests.cs`
- Test: `tests/QuantTrading.Charts.Tests/ChartLoopbackHostScannerApiTests.cs`

**Interfaces:**
- Consumes: `ScannerStrategyStore`, `ScannerStrategyRunner`, `StrategyCatalog`, `ITradingApplicationService`, `DesktopRuntimeService`, `KillSwitchCoordinator`, `FubonNeoMarketDataClient.GetPoolHealth()` (via broker-neutral health delegate from composition root so `Charts` stays decoupled where needed).
- Produces:
  - `ScannerStrategyLiveService` (`GetBootstrap()`, `SaveEntryAsync(...)`, `DeleteEntryAsync(string id)`, `StartEntryAsync(string id, CancellationToken)`, `StopEntryAsync(string id, CancellationToken)`, `FlattenEntryAsync(string id, CancellationToken)`, `GetSnapshot(string id)`, `GetSymbolDetail(string id, string symbol)`, `SubscribeStream(string id, CancellationToken) : IAsyncEnumerable<ScannerStreamPatchDto>`, `EstimateSubscriptionBudget(ScannerUniverseSpec)`)
  - HTTP/SSE routes in `ChartLoopbackHost.cs`:
    - `GET /api/scanner/bootstrap`
    - `POST /api/scanner/entries`, `PUT /api/scanner/entries/{id}`, `DELETE /api/scanner/entries/{id}`
    - `POST /api/scanner/entries/{id}/start`, `POST /api/scanner/entries/{id}/stop`, `POST /api/scanner/entries/{id}/flatten`
    - `POST /api/scanner/budget`
    - `GET /api/scanner/entries/{id}/snapshot`
    - `GET /api/scanner/entries/{id}/stream` (SSE `text/event-stream`, 250ms throttle)
    - `GET /api/scanner/entries/{id}/symbols/{symbol}/detail`
    - `GET /api/chart/strategy-scripts/template?kind=chartBar|multiSymbolScanner`

- [ ] **Step 1: Write failing service & loopback API tests (covering Review Focus #3 and #5)**

Create `tests/QuantTrading.Charts.Tests/ScannerStrategyLiveServiceTests.cs` and `tests/QuantTrading.Charts.Tests/ChartLoopbackHostScannerApiTests.cs`:

```csharp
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
```

And in `ChartLoopbackHostScannerApiTests.cs`:
- Test `GET /api/scanner/bootstrap` returns `MultiSymbolScanner` strategies and `POST /api/scanner/entries` → `GET /api/scanner/entries/{id}/snapshot` → `GET /api/scanner/entries/{id}/symbols/{symbol}/detail` → `POST /api/scanner/entries/{id}/flatten` round-trip over real loopback Kestrel server.
- Verify global Kill Switch stops all running scanner instances.

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests/QuantTrading.Charts.Tests/QuantTrading.Charts.Tests.csproj -c Release --filter "REQ014_AC07|REQ014_AC09|ScannerApi"`  
Expected: FAIL.

- [ ] **Step 3: Implement `ScannerStrategyLiveService` and wire `ChartHostFactory` + `ChartLoopbackHost`**

1. Implement `ScannerStrategyLiveService.cs`:
   - Resolves universe from catalog (all TAIFEX calendar spreads matching optional product root prefix + month filters, or explicit symbol list).
   - Validates `EstimateSubscriptionBudget` before start (blocks start if total subscriptions across all active scanner instances exceed `2,100`).
   - Enforces `enableLiveCalendarSpreadOrders` gate + connected account check when `ExecutionMode == "live"`.
   - Subscribes to market data events and dispatches `QuoteTick`/`TradeTick` to matching running `ScannerStrategyRunner`s; flushes coalesced `ScannerStreamPatchDto` to SSE subscribers every `250ms`.
   - Subscribes to global Kill Switch event to immediately flatten/stop all running scanner instances.
2. Wire `ScannerStrategyLiveService` in `ChartHostFactory.cs` and mount all `/api/scanner/*` endpoints + script template endpoint in `ChartLoopbackHost.cs`.

- [ ] **Step 4: Run full `QuantTrading.Charts.Tests` + analyzer build**

Run: `dotnet test tests/QuantTrading.Charts.Tests/QuantTrading.Charts.Tests.csproj -c Release && dotnet build src/QuantTrading.Charts/QuantTrading.Charts.csproj -c Release -warnaserror /p:EnforceCodeStyleInBuild=true /p:EnableNETAnalyzers=true`  
Expected: All existing + new tests PASS, 0 warnings / 0 errors.

- [ ] **Step 5: Commit**

```bash
git add src/QuantTrading.Charts/ tests/QuantTrading.Charts.Tests/
git commit -m "feat(charts): add ScannerStrategyLiveService and /api/scanner REST/SSE endpoints"
```

---

### Task 8: Frontend API Client & Virtual-Scroll Scanner Table (`500+` Rows)

**Files:**
- Create: `src/QuantTrading.Desktop/charts-host/src/scannerApi.ts`
- Create: `src/QuantTrading.Desktop/charts-host/src/scannerVirtualTable.ts`
- Test: `src/QuantTrading.Desktop/charts-host/src/scannerVirtualTable.test.ts`

**Interfaces:**
- Consumes: `settingsApi.ts` (`apiBase`, `getJson`, `sendJson`)
- Produces:
  - `scannerApi.ts`: `fetchScannerBootstrap`, `createScannerEntry`, `updateScannerEntry`, `deleteScannerEntry`, `startScannerEntry`, `stopScannerEntry`, `flattenScannerEntry`, `estimateScannerBudget`, `fetchScannerSnapshot`, `fetchScannerSymbolDetail`, `openScannerStream`
  - `scannerVirtualTable.ts`: `mountScannerVirtualTable(container: HTMLElement, options: ScannerVirtualTableOptions) : ScannerVirtualTableHandle` (`setColumns`, `setRows`, `applyPatch`, `setFilter`, `setSearch`, `setSort`, `selectSymbol`, `destroy`)

- [ ] **Step 1: Write failing virtual-table Vitest DOM tests (covering Review Focus #4 — 500+ rows bounded DOM)**

Create `src/QuantTrading.Desktop/charts-host/src/scannerVirtualTable.test.ts`:

```ts
// @vitest-environment happy-dom
import { describe, expect, it, vi } from 'vitest';
import { mountScannerVirtualTable } from './scannerVirtualTable';

describe('REQ014_AC08 scannerVirtualTable', () => {
  it('renders only a bounded viewport window for 600 spread rows and displays dynamic strategy columns', () => {
    const host = document.createElement('div');
    document.body.append(host);
    const onSelect = vi.fn();
    const table = mountScannerVirtualTable(host, {
      viewportHeightPx: 420,
      rowHeightPx: 28,
      overscan: 5,
      onSelectSymbol: onSelect,
    });

    table.setColumns([{ key: 'spreadWidth', label: '點差', align: 'right' }]);
    const rows = Array.from({ length: 600 }, (_, i) => ({
      symbol: `SP${String(i).padStart(4, '0')}`,
      bid1: -12,
      bid1Qty: 5,
      ask1: -11,
      ask1Qty: 8,
      lastPrice: -12,
      lastQty: 1,
      signalState: i === 5 ? 'Triggered' : 'Watching',
      signalReason: i === 5 ? 'Bid<=Threshold' : '',
      positionQty: i === 5 ? 1 : 0,
      workingOrderCount: 0,
      unrealizedPnL: i === 5 ? 400 : 0,
      customColumns: { spreadWidth: '1.0' },
      updatedAtMs: 1000,
    }));
    table.setRows(rows);

    const rendered = host.querySelectorAll('.owl-scanner-row');
    expect(rendered.length).toBeLessThan(40);
    expect(host.textContent).toContain('點差');
    expect(host.textContent).toContain('-12');

    table.setFilter('triggered');
    expect(host.querySelectorAll('.owl-scanner-row')).toHaveLength(1);
    expect(host.querySelector('.owl-scanner-row')?.textContent).toContain('SP0005');

    (host.querySelector('.owl-scanner-row') as HTMLElement).click();
    expect(onSelect).toHaveBeenCalledWith('SP0005');
    table.destroy();
  });
});
```

- [ ] **Step 2: Run test to verify failure**

Run: `npm test -- src/scannerVirtualTable.test.ts` (cwd: `src/QuantTrading.Desktop/charts-host`)  
Expected: FAIL (module not found).

- [ ] **Step 3: Implement `scannerApi.ts` and `scannerVirtualTable.ts`**

1. Implement `scannerApi.ts` with typed DTOs matching `ScannerStrategyModels.cs` and `EventSource` SSE helper (`openScannerStream`) with clean teardown and automatic fallback.
2. Implement `scannerVirtualTable.ts`:
   - Fixed sticky header combining core columns (`代號`, `買1(量)`, `賣1(量)`, `成交(量)`) + dynamic `customColumns` + status columns (`訊號`, `部位`, `掛單`, `未實現損益`).
   - Virtual scroll container computing `[startIdx, endIdx]` from `scrollTop / rowHeightPx ± overscan` so DOM node count stays `< 45` even for 1,000 rows.
   - Filter modes (`all`, `triggered`, `working`, `position`, `faulted`), substring search, and priority sort (signal/position first, or by column).
   - Preserves negative/zero formatting (`-12`, `0`) with `tabular-nums` alignment.

- [ ] **Step 4: Run Vitest**

Run: `npm test -- src/scannerVirtualTable.test.ts`  
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/QuantTrading.Desktop/charts-host/src/scannerApi.ts src/QuantTrading.Desktop/charts-host/src/scannerVirtualTable.ts src/QuantTrading.Desktop/charts-host/src/scannerVirtualTable.test.ts
git commit -m "feat(charts-host): add scanner REST/SSE client and virtualized 500+ row table"
```

---

### Task 9: `策略中心` Workspace UI, Universe Picker, Script Template Selector & Shell Integration

**Files:**
- Create: `src/QuantTrading.Desktop/charts-host/src/scannerUniverseModal.ts`
- Create: `src/QuantTrading.Desktop/charts-host/src/scannerHubPage.ts`
- Modify: `src/QuantTrading.Desktop/charts-host/src/strategyScriptModal.ts`
- Modify: `src/QuantTrading.Desktop/charts-host/index.html:12-46`
- Modify: `src/QuantTrading.Desktop/charts-host/src/main.ts:37-108`
- Modify: `src/QuantTrading.Desktop/charts-host/src/shell.css`
- Modify: `src/QuantTrading.Desktop/charts-host/src/shellLayout.test.ts`
- Test: `src/QuantTrading.Desktop/charts-host/src/scannerHubPage.dom.test.ts`

**Interfaces:**
- Consumes: `scannerApi.ts`, `scannerVirtualTable.ts`, `strategyScriptModal.ts`, `modalStack.ts`
- Produces:
  - `renderScannerHub(root: HTMLElement, options: { getAccountId: () => string | undefined; setStatus: (msg: string) => void }) : Promise<void>`
  - `openScannerUniverseModal(entry: ScannerStrategyEntry) : Promise<ScannerUniverseUpdate | null>`
  - Top-nav button `<button type="button" class="oac-btn owl-nav-btn" data-page="scanner">策略中心</button>` and `<section class="owl-page owl-hidden" data-page="scanner" id="page-scanner"></section>`

- [ ] **Step 1: Write failing DOM tests for `策略中心` workspace & shell layout (covering Review Focus #5 and AC08–AC10)**

Create `src/QuantTrading.Desktop/charts-host/src/scannerHubPage.dom.test.ts` testing:
1. Rendering sidebar list, KPI bar (showing WS shard health `3/7` and subscription count), virtualized spread table, and clicking a row to open the 5-level depth + orders/logs drawer.
2. Live mode confirmation dialog & displaying server rejection message cleanly when live spread execution is gated off.
3. Universe modal live subscription budget warning when `symbols × channels > 2,100`.
4. Updating `shellLayout.test.ts` to assert `data-page="scanner"` and `id="page-scanner"` exist while preserving EVERY existing assertion untouched.

- [ ] **Step 2: Run tests to verify failure**

Run: `npm test -- src/scannerHubPage.dom.test.ts src/shellLayout.test.ts`  
Expected: FAIL.

- [ ] **Step 3: Implement `scannerUniverseModal.ts`, `scannerHubPage.ts`, script template selector, and shell wiring**

1. Create `scannerUniverseModal.ts` supporting TAIFEX calendar-spread catalog filter (product roots + month filter) or manual symbol list, calling `estimateScannerBudget` to display live `檔數 × 頻道數 → 需 N/7 條 WS 連線` and blocking save when `> 2,100`.
2. Create `scannerHubPage.ts` implementing the 2-column `策略中心` layout from the spec:
   - Left sidebar: strategy instance list with `SIM` / `LIVE` badge, running state, symbol count, position/PnL summary, `+ 新增策略`, `+ 新增腳本`.
   - Right header: mode badge (`模擬 SIM` blue / `實盤 LIVE` amber-red), start/stop button (with explicit `confirm` on `LIVE`), parameter modal (reusing parameter schema rendering), universe picker button, Roslyn script editor button, `全平` button.
   - KPI strip: monitored count, WS shard pool health (`activeShards/7`, `totalSubs/capacity`), triggered count, working orders, open positions, realized/unrealized PnL.
   - Filter/search/sort bar + `mountScannerVirtualTable`.
   - Collapsible bottom drawer on row click: 5-level bid/ask depth table + per-symbol working orders/fills + symbol logs.
   - Properly closes SSE stream on page leave or entry switch to prevent leaked connections.
3. Extend `strategyScriptModal.ts` so creating a new script offers template choice: `單商品線圖策略 (StrategyBase)` vs `多標的即時掃描策略 (ScannerStrategyBase)`.
4. Wire `index.html`, `main.ts` (`PageId` union includes `'scanner'`), and `shell.css` styles using existing `--oac-*` tokens.

- [ ] **Step 4: Run all Vitest tests & rebuild `charts-host/dist`**

Run: `npm test && npm run build` (cwd: `src/QuantTrading.Desktop/charts-host`)  
Expected: All Vitest suites PASS and `dist/` builds cleanly with zero errors.

- [ ] **Step 5: Commit**

```bash
git add src/QuantTrading.Desktop/charts-host/
git commit -m "feat(charts-host): add 策略中心 multi-symbol scanner workspace and rebuild dist"
```

---

### Task 10: End-to-End Verification & Regression Gate

**Files:**
- Verify: entire solution (`QuantTrading.sln`) + `charts-host` Vitest & dist build

**Interfaces:**
- Consumes: Tasks 1–9
- Produces: Verified green build, analyzer pass, full test pass, zero regression in MultiCharts chart strategy path (`REQ014_AC10`).

- [ ] **Step 1: Run full frontend test suite & production build**

Run: `npm test && npm run build` (cwd: `src/QuantTrading.Desktop/charts-host`)  
Expected: 100% PASS, `dist/` up to date.

- [ ] **Step 2: Run full .NET analyzer build (matching CI)**

Run: `dotnet build QuantTrading.sln --configuration Release -warnaserror /p:EnforceCodeStyleInBuild=true /p:EnableNETAnalyzers=true` (on Linux, run across all non-WPF projects or full CI workflow)  
Expected: 0 warnings, 0 errors.

- [ ] **Step 3: Run full .NET test suite including existing ChartStrategy, Backtest, Portfolio, Execution, and Fubon suites**

Run: `dotnet test tests/QuantTrading.Domain.Tests tests/QuantTrading.Execution.Tests tests/QuantTrading.Strategy.Tests tests/QuantTrading.Adapters.Fubon.Tests tests/QuantTrading.Charts.Tests tests/QuantTrading.Desktop.Tests -c Release`  
Expected: 0 failed, all existing `ChartStrategy*` / `StrategyBase*` / `Backtest*` tests untouched and passing alongside all new `REQ014_AC*` tests.

- [ ] **Step 4: Verify live spread order gate defaults & clean git status**

Confirm `EnableLiveCalendarSpreadOrders` defaults to `false` until human explicitly approves `ADR-009` and `REQ-014`, and confirm no temporary files or credentials are staged.
