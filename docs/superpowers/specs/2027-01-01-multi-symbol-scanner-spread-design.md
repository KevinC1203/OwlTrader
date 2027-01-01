# Multi-Symbol Scanner Strategy Platform & TAIFEX Calendar Spread Design

**Date:** 2027-01-01  
**Status:** Proposed (pending user review; live native spread execution gated on ADR-009 / REQ-014 human approval)  
**Selected Approach:** Approach A — Unified Strategy Platform (`StrategyKind` routing) + Dedicated Multi-Symbol Scanner Workspace (`策略中心`)

---

## 1. Intent & Why

OwlTrader originally followed a MultiCharts-inspired model where strategy authoring, backtesting, optimization, and live execution center on **one primary chart symbol (`Data1`)** with optional reference bar series (`Data2`/`Data3`) and a single virtual net position (`StrategyBase` + `ChartStrategyLiveService` + chart sidebar).

The user wants to add a **TAIFEX listed calendar-spread strategy** that simultaneously monitors **hundreds of exchange-listed calendar spread contracts** via their real-time 5-level orderbooks (`books`) and tick trades (`trades`), automatically executing native calendar-spread entry/exit orders when conditions match. Crucially:

1. **Preserve the original MultiCharts chart-strategy workflow completely untouched** (`StrategyBase`, chart markers, bar backtest, optimization, chart sidebar).
2. **Support live-quote Simulation (real-time market data + simulated fill matching) and Live execution** — no historical multi-symbol orderbook backtest required.
3. **Reuse C# Roslyn hot-reload scripts** so users can write/edit strategy code and parameters directly in the desktop UI.
4. **Stay extensible** so future non-chart strategy paradigms (pairs trading, options scanners, cross-asset rotation, etc.) plug into the same platform without duplicating runners, Roslyn compilation, risk controls, or UI shells.

---

## 2. Goals, Non-Goals, and Anti-Goals

### Goals
- Introduce a **Strategy Kind** abstraction (`StrategyKind.ChartBar` vs `StrategyKind.MultiSymbolScanner`) in `QuantTrading.Strategy` so `RoslynStrategyLoader` and `StrategyCatalog` load and hot-reload both chart strategies and multi-symbol scanner strategies seamlessly.
- Add **`ScannerStrategyBase`** in `QuantTrading.Strategy` with event-driven callbacks (`OnQuote`, `OnTrade`, `OnOrderEvent`, `OnTimer`), per-symbol order/position queries, and strategy-declared **custom monitor columns** (`ScannerColumnDefinition` + `UpdateRowMetrics`) for the UI grid.
- Extend `QuantTrading.Domain` (broker-neutral) with optional 5-level depth levels on `QuoteTick` (`OrderBookLevel`) and optional second-leg calendar spread specification on `OrderRequest`/`Order` (`OrderSpreadLeg`), allowing `<= 0` spread limit prices.
- Upgrade `FubonNeoMarketDataClient` with an internal **WebSocket sharding pool** (`≤ 300` subscriptions per connection, `≤ 7` connections max, single login) so hundreds of spread symbols (`books` + `trades`) stay strictly within Fubon Neo rate limits with reconnect & watchdog support.
- Build **`ScannerStrategyLiveService`** (parallel to `ChartStrategyLiveService`) that routes all orders through the shared **Trading Core** (`RiskEngine`, `ExecutionEngine`, `Portfolio`, `TradingCalendar`, Kill Switch) and supports toggling each strategy instance between **Simulation (`sim`)** (real-time quotes + simulated spread matcher) and **Live (`live`)** (Fubon native spread execution).
- Add a dedicated **`策略中心` (Scanner Workspace)** tab in `charts-host` featuring a strategy instance sidebar, Roslyn script/parameter modals, summary KPI bar (including WS shard health), filterable/sortable **virtual-scroll 500+ row real-time table**, and an expandable per-symbol 5-level depth & order/log drawer.
- Ship a built-in / template Roslyn C# script **`CalendarSpreadScannerStrategy`** demonstrating native TAIFEX calendar-spread monitoring and execution.

### Non-Goals
- Historical multi-symbol 5-level orderbook backtesting or parameter optimization for scanner strategies.
- Synthetic two-leg (outright near + outright far) execution or legging-risk chasing engines (only exchange-listed native calendar spread orders).
- Options combo orders or stock orders (stock/option order execution remains gated under `REQ-013`).
- Refactoring or replacing `StrategyBase`, `ChartStrategyLiveService`, `BacktestHub`, or the Chart page's MultiCharts workflow.

### Anti-Goals (Failure Modes to Avoid)
- **Breaking existing MultiCharts chart strategies** or forcing `StrategyBase` to hold 500 symbols.
- **Blocking the single-writer Trading Core thread** or flooding the WebView2 UI with 500 unthrottled DOM updates per second.
- **Violating Fubon WebSocket limits** (subscribing >300 channels on one socket) or sending reversed spread leg orders (far month in leg 1 → Fubon error `[8481722]`).
- **Bypassing `RiskEngine`, `AccountId` routing, or Kill Switch** in scanner strategies.
- **Leaking Fubon SDK types into `QuantTrading.Domain` or `QuantTrading.Strategy`**, or using `double` for prices/money/PnL.

---

## 3. Governance & Constraints

Per `AGENTS.md` and `docs/README.md`:
1. **Architecture & Dependencies (`docs/ARCHITECTURE.md` §6)**:
   - `Domain` has zero project references (no broker SDK types).
   - `Strategy` references `Domain` and `Abstractions` only.
   - `Adapters.Fubon` never becomes a dependency of `Domain`, `Core`, `Risk`, `Portfolio`, `Strategy`, or `Backtest`.
2. **Financial Math (`ADR-003`)**: All prices, spread quotes, quantities, fees, and PnL use `decimal` / domain `Price`, `Quantity`, `Money`.
3. **Single-Writer Core (`ADR-002`)**: Broker/WebSocket callbacks normalize and enqueue to core ingress only; authoritative order/position/account mutations happen only on the Trading Core thread.
4. **Native Spread Order Specification Gate (`REQ-002`, `REQ-007`)**:
   - `REQ-002` v0.2 currently excludes spread/combo orders. Adding live TAIFEX calendar-spread order submission requires a new **ADR-009 (Proposed → Accepted)** and **REQ-014 (Proposed → Approved)**.
   - Until human approval of ADR-009 / REQ-014 is recorded, live spread order submission to Fubon MUST remain gated behind an explicit capability/approval flag (default `false` in production config; Simulation mode works immediately).
5. **Packages & Persistence**: Do not add/upgrade NuGet or npm packages. Scanner strategy configurations persist as JSON under the existing desktop settings layout (parallel to `chart-strategies.json`, e.g., `scanner-strategies.json`) without altering SQLite journal schema (`ADR-006`).
6. **Prebuilt `charts-host/dist`**: After every frontend change, rebuild `src/QuantTrading.Desktop/charts-host/dist/` (`npm run build`) and run `npm test`.

---

## 4. Approaches Considered

| Approach | Summary | Trade-offs | Decision |
| --- | --- | --- | --- |
| **A. Unified Strategy Platform (`StrategyKind`) + Dedicated `策略中心` Tab** | Keep `StrategyBase` (`ChartBar`) untouched; add parallel `ScannerStrategyBase` (`MultiSymbolScanner`), shared Roslyn loader/catalog, parallel `ScannerStrategyLiveService` wired to shared Trading Core, and a dedicated `策略中心` UI tab with virtualized grid & strategy-declared custom columns. | Zero risk to MultiCharts workflow; clean reuse of Roslyn, Risk, Kill Switch, Accounts; future strategy kinds plug in cleanly. Slightly more upfront abstraction for `StrategyKind` & custom columns. | **Selected** |
| **B. Spread-Only Dedicated Module & Tab** | Build `SpreadScannerService` + `/api/spread/*` + hard-coded spread UI table. | Fastest initial ship, but adding any other multi-symbol strategy later forces duplicating runner, APIs, and UI pages. | Rejected |
| **C. Extend `StrategyBase` & Chart Sidebar to N Symbols** | Retro-fit `StrategyBase` (`Data1`) and `ChartLiveStrategyRunner` for 500 symbols + popup table. | High regression risk to bar backtest/optimization/virtual positions; poor UX for monitoring 500 contracts from a chart sidebar. | Rejected |

---

## 5. System Architecture

```text
┌────────────────────────────────────────────────────────────────────────────┐
│ Desktop UI (charts-host WebView2)                                          │
│  ├── [圖表] Chart Page (UNTOUCHED: MultiCharts ChartBar strategies)        │
│  ├── [策略中心] Scanner Workspace (NEW: MultiSymbolScanner + future kinds) │
│  └── [回測 / 商品 / 商品設定 / 系統 / 經紀商 / 緊急全平] (SHARED)             │
└──────────────────────────┬─────────────────────────────┬───────────────────┘
                           │ /api/chart/strategies       │ /api/scanner/* + SSE
                           ▼                             ▼
┌────────────────────────────────────┐   ┌───────────────────────────────────┐
│ ChartStrategyLiveService (UNTOUCHED)│   │ ScannerStrategyLiveService (NEW)  │
│  - ChartLiveStrategyRunner (Data1) │   │  - ScannerStrategyRunner (N syms) │
│  - Bar aggregation + VirtualPos    │   │  - Quote/Trade dispatch + Timer   │
└──────────────────┬─────────────────┘   │  - Sim (SimulatedVenue) / Live    │
                   │                     │  - Throttled UI Projection (250ms)│
                   │                     └────────────────┬──────────────────┘
                   │ Shared RoslynStrategyLoader &        │
                   │ StrategyCatalog (StrategyKind)       │
                   ▼                                      ▼
┌────────────────────────────────────────────────────────────────────────────┐
│ Shared Trading Core (Single-Writer Thread, ADR-002 / ADR-007)              │
│  DataEngine ──► Cache ──► RiskEngine ──► ExecutionEngine ──► Portfolio     │
│  (TradingCalendar + KillSwitchCoordinator + Multi-Account Routing)         │
└──────────────────────────┬──────────────────────────────┬──────────────────┘
                           │                              │
                           ▼                              ▼
┌────────────────────────────────────┐   ┌───────────────────────────────────┐
│ FubonNeoMarketDataClient (UPGRADED)│   │ FubonNeoExecutionClient (UPGRADED)│
│  - FubonNeoWebSocketPool           │   │  - FubonNeoOrderCodec:            │
│    • ≤300 subs/conn, ≤7 conns      │   │    • Single-leg (existing)        │
│    • books (5-level) + trades      │   │    • Calendar spread leg1+leg2    │
│    • Reconnect + liveness watchdog │   │    • Near-month-first validation  │
└────────────────────────────────────┘   └───────────────────────────────────┘
```

### 5.1 Domain Extensions (`QuantTrading.Domain`)
1. **5-Level Depth on `QuoteTick`** (`MarketData.cs`):
   - Add `public readonly record struct OrderBookLevel(Price Price, Quantity Size);`
   - Add optional properties on `QuoteTick`:
     - `public IReadOnlyList<OrderBookLevel>? Bids { get; init; }`
     - `public IReadOnlyList<OrderBookLevel>? Asks { get; init; }`
   - Existing callers constructing `QuoteTick` without `Bids`/`Asks` remain 100% source- and binary-compatible.
2. **Broker-Neutral Calendar Spread Contract & Order Leg** (`Orders.cs`, `CalendarSpreadSpec.cs`):
   - Add `public sealed record OrderSpreadLeg(InstrumentId InstrumentId, OrderSide Side);`
   - Add optional `public OrderSpreadLeg? SecondLeg { get; init; }` on `OrderRequest` and `Order` (plus `public bool IsSpreadOrder => SecondLeg is not null;`).
   - Add `CalendarSpreadSymbol` parser/helper in `QuantTrading.Domain` (broker-neutral): represents a listed calendar spread `(InstrumentId SpreadId, InstrumentId NearLeg, InstrumentId FarLeg)` and validates that `NearLeg` expiry strictly precedes `FarLeg` expiry (`NearExpiry < FarExpiry`) so leg ordering is enforced before hitting any adapter.
   - `OrderRequestValidation.ValidateShape`: allows `LimitPrice <= 0` when `request.IsSpreadOrder` is true, while preserving existing validation for single-leg orders.

### 5.2 Strategy Kind & `ScannerStrategyBase` (`QuantTrading.Strategy`)
1. **`StrategyKind` enum** (`StrategyKind.cs`):
   - `ChartBar = 0` (existing `StrategyBase`)
   - `MultiSymbolScanner = 1` (new `ScannerStrategyBase`)
   - Extensible for future kinds (e.g., `PairsTrading`, `OptionsScanner`, `PortfolioRotation`).
2. **Unified Roslyn Discovery & Catalog**:
   - `LoadedStrategyType` and `StrategyCatalogEntry` gain `StrategyKind Kind` (defaulting to `StrategyKind.ChartBar` for `StrategyBase`).
   - `RoslynStrategyLoader.DiscoverTypes` recognizes both `StrategyBase` (`ChartBar`) and `ScannerStrategyBase` (`MultiSymbolScanner`).
   - `StrategyCatalog` keeps `Create(string strategyId, ...)` for `StrategyBase` unchanged and adds `CreateScanner(string strategyId, IReadOnlyDictionary<string, string> parameters)` + `EntriesByKind(StrategyKind kind)`.
   - `RoslynStrategyLoader` includes `QuantTrading.Abstractions` and `QuantTrading.Domain` references and global usings so scanner scripts can use `QuoteTick`, `TradeTick`, `OrderBookLevel`, `OrderEvent`, `OrderSide`, `Price`, `Quantity`, `InstrumentId` cleanly.
3. **`ScannerStrategyBase` contract** (`ScannerStrategyBase.cs`):
   - Metadata via existing `[Strategy("id", "顯示名稱", "說明")]` and `[StrategyParameter(...)]` attributes.
   - Lifecycle & callbacks:
     - `public virtual IReadOnlyList<ScannerColumnDefinition> DeclareColumns() => [];`
     - `public virtual void OnStart(IScannerStrategyContext context) {}`
     - `public virtual void OnQuote(InstrumentId symbol, QuoteTick quote) {}`
     - `public virtual void OnTrade(InstrumentId symbol, TradeTick trade) {}`
     - `public virtual void OnOrderEvent(OrderEvent orderEvent) {}`
     - `public virtual void OnTimer(UtcNanoseconds now) {}`
     - `public virtual void OnStop() {}`
   - **`IScannerStrategyContext`**:
     - `IReadOnlyList<InstrumentId> Universe { get; }`
     - `IClock Clock { get; }`
     - `QuoteTick? GetLatestQuote(InstrumentId symbol);`
     - `TradeTick? GetLatestTrade(InstrumentId symbol);`
     - `ScannerSymbolPosition GetPosition(InstrumentId symbol);`
     - `IReadOnlyList<Order> GetWorkingOrders(InstrumentId symbol);`
     - `string SubmitSpreadLimitOrder(InstrumentId spreadId, OrderSide side, decimal price, int quantity, TimeInForce tif = TimeInForce.ImmediateOrCancel, string? tag = null);`
     - `string SubmitSingleLimitOrder(InstrumentId symbol, OrderSide side, decimal price, int quantity, TimeInForce tif = TimeInForce.Day, string? tag = null);`
     - `void CancelOrder(string clientOrderId);`
     - `void SetRowState(InstrumentId symbol, ScannerSignalState state, string? reason, IReadOnlyDictionary<string, string>? customColumns = null);`
     - `void Log(StrategyLogLevel level, string message);`

### 5.3 Fubon Adapter Upgrades (`QuantTrading.Adapters.Fubon`)
1. **Multi-WebSocket Sharding Pool (`FubonNeoWebSocketPool.cs`)**:
   - Manages up to `MaxConnections = 7` concurrent `FutureOption` WebSocket clients (via `init_realtime` + `connect` on the single logged-in session), capping each shard at `MaxSubscriptionsPerConnection = 300` (counted strictly as `symbol × channel`, e.g., 150 symbols × 2 channels = 300 per shard).
   - Tracks per-shard health: `ShardIndex`, `State` (`Connected`/`Connecting`/`Degraded`/`Disconnected`), `SubscriptionCount`, `LastMessageUtc`, `ReconnectCount`.
   - Implements exponential-backoff reconnect (1s, 2s, 4s, 8s, capped at 30s; never tight-looping to prevent broker ban) and a liveness watchdog (re-checks stale shards during active trading sessions).
   - Exposes `FubonNeoMarketDataClient.GetPoolHealth()` so the UI KPI bar displays live shard health (e.g. `WS分片 3/7 正常 · 760/900 訂閱`).
   - `FubonNeoBooksMessageParser.ParseBooksMessage` populates `QuoteTick.Bids` and `QuoteTick.Asks` (up to 5 levels) in addition to top-of-book `BidPrice`/`AskPrice`/`BidSize`/`AskSize`.
2. **Native Calendar Spread Order Encoding (`FubonNeoOrderCodec.cs`)**:
   - When `order.SecondLeg is not null`:
     - Validates `NearLeg` expiry `< FarLeg` expiry (prevents `[8481722]`).
     - Resolves broker order symbols for both legs via `FubonInstrumentSymbols.ResolveOrderSymbol` (or `ConvertSymbol` fallback).
     - Enforces allowed TIF (`ROD` / `IOC` for futures calendar spreads; rejects unsupported combinations).
     - Encodes `priceString` preserving `0` and negative decimals (e.g. `"-12"`, `"0"`, `"5.5"`).
     - Passes `buySell2` and `symbol2` into `new FutOptOrder(...)`.
   - Parses second-leg fields (`symbolLeg2`, `expiryDateLeg2`, `buySellLeg2`) in execution reports so fills and working orders map back cleanly to the spread `ClientOrderId` / `OrderId`.

### 5.4 Scanner Runtime & Simulation Engine (`QuantTrading.Charts` / `QuantTrading.Strategy`)
1. **Persistence (`ScannerStrategyStore.cs`)**:
   - Persists `scanner-strategies.json` in desktop settings root:
     - `entries[]`: `id`, `displayName`, `strategyId`, `strategyKind`, `executionMode` (`"sim"` | `"live"`), `accountId`, `enabled`, `universeSource` (`"taifex-all-calendar-spreads"` | `"custom-list"` | `"catalog-filter"`), `universeFilter` (product prefixes, min/max months, explicit symbols), `subscribeBooks`, `subscribeTrades`, `timerIntervalMs`, `strategyParameters`, `riskLimits` (max working orders per strategy, max total open lots, max orders per second, max daily loss TWD), `customState`.
2. **Execution Modes**:
   - **`sim` (Live-Quote Simulation)**: Uses real-time Fubon WebSocket quotes/trades + a local `ScannerSimulatedMatcher` (matches spread limit orders against live opposing top-of-book `Ask`/`Bid` for `IOC` or resting `ROD` orders, tracks simulated working orders, simulated fills, per-symbol positions, and realized/unrealized PnL in `decimal`). Zero broker order calls.
   - **`live` (Real Broker Execution)**: Requires `LiveTradingEnabled`, active multi-broker runtime, valid `AccountId`, and ADR-009/REQ-014 spread-execution approval flag. Routes orders through Trading Core `RiskEngine` + `ExecutionEngine` + Kill Switch.
3. **Core-Safe Dispatch & Throttled UI Projection (`ScannerStrategyLiveService.cs`, `ScannerProjectionHub.cs`)**:
   - Market events from `FubonNeoWebSocketPool` enter the core ingress; per-symbol strategy callbacks run deterministically with bounded work (per-callback latency tracked; unhandled exceptions fault only that strategy instance without crashing the Trading Core or chart strategies).
   - UI projection maintains a lock-free/snapshot table of `ScannerRowSnapshot` per symbol (`symbol`, `nearLeg`, `farLeg`, `bid1`, `bid1Qty`, `ask1`, `ask1Qty`, `lastPrice`, `lastQty`, `spreadWidth`, `signalState`, `signalReason`, `positionQty`, `workingOrderCount`, `unrealizedPnL`, `customColumns`, `updatedAtMs`) and pushes coalesced diffs or snapshots to the frontend at **250ms–500ms intervals** via **SSE (`/api/scanner/stream`)** + initial REST snapshot (`/api/scanner/entries/{id}/snapshot`).
   - Full 5-level depth for the currently inspected symbol is fetched/streamed on demand (`/api/scanner/entries/{id}/symbols/{symbol}/depth`) so we never serialize 500 × 10 depth levels over HTTP every 250ms.

### 5.5 HTTP / SSE API Surface (`ChartLoopbackHost.cs`)
- `GET /api/scanner/bootstrap` — returns saved scanner entries, registered `MultiSymbolScanner` Roslyn strategies (with parameter schema + declared columns), and WS pool health.
- `POST /api/scanner/entries` / `PUT /api/scanner/entries/{id}` / `DELETE /api/scanner/entries/{id}` — CRUD for scanner strategy instances.
- `POST /api/scanner/entries/{id}/start` / `POST /api/scanner/entries/{id}/stop` — start/stop a scanner instance (validates WS shard budget, account, and `sim`/`live` safety gates).
- `GET /api/scanner/entries/{id}/snapshot` — current KPI summary + all monitored rows (for initial paint & fallback polling).
- `GET /api/scanner/entries/{id}/stream` — Server-Sent Events (SSE) throttled updates (KPI + changed rows + strategy log entries).
- `GET /api/scanner/entries/{id}/symbols/{symbol}/detail` — 5-level orderbook (`Bids`/`Asks`), working orders, recent fills, and symbol-scoped logs.
- `POST /api/scanner/entries/{id}/flatten` — cancel all working orders and flatten positions owned by this scanner instance (in addition to global Kill Switch).
- Reuses existing `/api/chart/strategy-scripts/*` (extended with `kind` filter/template support so creating a new script lets the user pick template: **線圖 K 棒策略 (`StrategyBase`)** vs **多標的掃描策略 (`ScannerStrategyBase`)**).

---

## 6. UI Design (`策略中心` Workspace)

### 6.1 Navigation Integration (`index.html`)
Add one top-level nav button right next to `圖表`:
```text
OwlTrader | [圖表] | [策略中心] | [登入] | [經紀商] | [商品轉換] | [回測] | [商品] | [商品設定] | [系統] | [緊急全平] ... [帳號 ▾]
```
- `圖表` page remains **100% unchanged** for MultiCharts single-symbol chart strategies.
- `策略中心` hosts all non-chart strategy instances (starting with `MultiSymbolScanner` / calendar spreads; future strategy kinds add a badge and optional view preset inside the same workspace).

### 6.2 Layout Wireframe (`scannerHubPage.ts`)

```text
┌───────────────────────────┬──────────────────────────────────────────────────────────────────────┐
│ 策略清單 (260px)           │ 標題列：跨月價差掃描 [模擬 SIM] [運行中]                               │
│ [+ 新增策略] [新增腳本]     │        帳號:[富邦期貨▾]  [啟動/停止] [參數] [標的池] [編輯腳本] [全平]  │
│                           ├──────────────────────────────────────────────────────────────────────┤
│ ▸ 跨月價差掃描              │ KPI 狀態條：                                                          │
│   [SIM] 運行中 · 380 檔    │ 監控 380 檔 │ WS分片 3/7 (760/900) │ 訊號 4 │ 掛單 2 │ 持倉 3 組 │ 損益  │
│   持倉 3 組  +4,200        ├──────────────────────────────────────────────────────────────────────┤
│                           │ 篩選列：[全部(380)] [訊號中(4)] [有掛單(2)] [有持倉(3)] [異常(0)]        │
│   (未來其他多標的策略...)   │ 搜尋:[輸入代號/商品...]  排序:[優先顯示訊號與持倉 ▾]  [僅看活躍價差 ☑]  │
│                           ├──────────────────────────────────────────────────────────────────────┤
│                           │ 虛擬捲動掃描總表（固定表頭，支援 500+ 列 60fps 捲動）                    │
│                           │ 代號        買1(量)   賣1(量)   成交(量)  [策略自訂欄...] 狀態   部位 損益│
│                           │ TX01/02    -12 (5)   -11 (8)   -12 (1)   點差=1  ★觸發  掛單  +1  +400 │
│                           │ MX01/02    -12 (12)  -11 (9)   -11 (2)   點差=1  監控中  -     0     0 │
│                           │ CD01/02    +2.5(3)   +3.0(4)   +2.5(1)   點差=.5 持倉中  -    -2  +800 │
│                           ├──────────────────────────────────────────────────────────────────────┤
│                           │ 下方詳情抽屜（點選任一列展開，可收合，高度可調）：                       │
│                           │ [即時五檔盤口 (5 Bid / 5 Ask)]  │ [該檔委託/成交]  │ [策略觸發日誌]      │
└───────────────────────────┴──────────────────────────────────────────────────────────────────────┘
```

### 6.3 Key UX Details
1. **Virtual Scroll Table (`scannerVirtualTable.ts`)**: Renders only visible rows (~25–35 DOM rows) plus a small overscan buffer, with fixed row height (`28px`) and tabular numbers (`font-variant-numeric: tabular-nums`), so 500–1,000 contracts stay completely smooth even during rapid quote updates.
2. **Dynamic Strategy Columns**: Columns declared by `ScannerStrategyBase.DeclareColumns()` are appended automatically after core market columns (`代號`, `買1`, `賣1`, `成交`), allowing future strategies to display custom metrics (e.g., Z-score, implied spread, IV rank, delta) with zero UI code changes.
3. **Safety Visual Distinction**: `模擬 SIM` uses cool blue/neutral badge; `實盤 LIVE` uses high-contrast amber/red badge and requires explicit confirmation dialog before starting (plus blocked with clear message if ADR-009/REQ-014 live spread approval flag is off or broker is disconnected).
4. **Universe Picker Modal (`scannerUniverseModal.ts`)**: Lets users pick either:
   - All TAIFEX calendar spreads from the local instrument catalog (with optional product prefix filter, e.g. `TX,MX,MTX` or all stock futures, and near/far month pair filter), or
   - Manual symbol list import/edit, showing live **estimated WS subscription count and required shards** (e.g., `380 檔 × (五檔+逐筆) = 760 訂閱 → 需 3/7 條連線`) before saving.
5. **Script Editor Integration**: Reuses `strategyScriptModal.ts`, adding a template selector when creating a new script (`單商品線圖策略` vs `多標的即時掃描策略`) and hot-reloading both catalogs on save.

---

## 7. What's Left to the Builder

- Exact CSS color tokens reusing existing `--oac-*` variables in `shell.css`.
- Exact default throttle interval (default `250ms`, configurable via constructor parameter for tests).
- Exact sample logic inside the starter `CalendarSpreadScannerStrategy.cs` template (clean, safe, well-commented spread bid/ask threshold example that users edit via Roslyn UI).
