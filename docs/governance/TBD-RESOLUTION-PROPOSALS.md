# TBD resolution proposals

**Status:** Proposed (decisions below incorporated into REQ/ADR patches on 2026-12-12 Asia/Taipei)  
**Purpose:** Replace former `[TBD]` placeholders with explicit decisions, paper-test gates, and configuration hooks.

## Sign-off record

| Tier | Topics | Status | Date |
| --- | --- | --- | --- |
| P0 | Bar convention, Expired/status 90/Unknown, calendar bundle, golden manifest | **Signed** (plan implementation) | 2026-12-12 |
| P1 | REQ-001 stale/serial, REQ-003 symbol/reconcile | **Signed** (spec + loader) | 2026-12-12 |
| P2 | Risk limits schema, kill switch flatten, REQ-006 rollover | **Signed** (schema; values non-binding in example) | 2026-12-12 |
| P3 | ADR-002 ingress SLA, ADR-006 SQLite | **Signed** | 2026-12-12 |
| Paper | Fubon SDK empirical checklist | **Pending** — see [fubon-paper-evidence.md](../testing/fubon-paper-evidence.md) | — |

## How to read each entry

- **Decision:** binding text once merged into REQ/ADR.
- **Paper test:** must be recorded before Live trading; does not block backtest/research when marked optional.
- **Nautilus note:** orientation only; OwlTrader deliberately differs where REQ/AC already commit (e.g. start-stamped bars).

---

## A. Market data and bars (REQ-001, DOMAIN_MODEL, golden)

### A.1 Stale quote seconds

| Field | Value |
| --- | --- |
| **Decision** | Config `staleQuoteSecondsDay` default **30**, `staleQuoteSecondsNight` default **60** (non-HFT index futures). Stale affects risk reference price and new-order checks only; ticks are not dropped. |
| **Config** | [`risk.limits.schema.json`](../config/risk.limits.schema.json) |
| **Paper test** | Optional: measure typical inter-trade gap in production session. |
| **Nautilus** | Data health thresholds are configurable per deployment. |

### A.2 Trade `serial` scope and gaps

| Field | Value |
| --- | --- |
| **Decision** | Per `(InstrumentId, Session, SubscriptionId)` monotonic `serial`. Reconnect reset → treat as **gap** (`MarketDataCache.MarkGap`), emit validation warning, no silent fill. Dedup key: `(InstrumentId, Serial, ExchangeTime)`. |
| **Code** | [`MarketDataCache.TryAdvanceSourceSequence`](../src/QuantTrading.Cache/MarketDataCache.cs) |
| **Paper test** | **Required** for Live: confirm monotonicity and reconnect behavior. |

### A.3 `total.tradeVolume` for miss detection

| Field | Value |
| --- | --- |
| **Decision** | **Not** the primary gap detector; auxiliary warning if Δvolume ≠ sum(trades) since last checkpoint. Authority: serial + non-droppable trade events. |

### A.4 Official Fubon candles vs internal bars

| Field | Value |
| --- | --- |
| **Decision** | MVP strategies and backtests use **INTERNAL** bars from `TradeTick` (REQ-001 AC-01/02). Fubon `candles` are **EXTERNAL**; import only after timestamp mapping is verified. Opening auction: first non-trial trade after session open belongs to the current minute bar; no synthetic auction bar. |
| **Nautilus** | INTERNAL vs EXTERNAL bars; execution simulation uses `ts_init` at bar **close** to avoid look-ahead. OwlTrader: strategies receive **`IsClosed=true`** bars only; convention remains **start-stamped** (`StartTimestamp`); backtest applies bar fills before logging BAR (see `BacktestEngine`). |

### A.5 Golden `barTimestampConvention`

| Field | Value |
| --- | --- |
| **Decision** | `StartStamped_LeftClosedRightOpen` |
| **Fixture** | [`tests/fixtures/golden/manifest.json`](../../tests/fixtures/golden/manifest.json) |

---

## B. Order management (REQ-002, REQ-008)

### B.1 Market / range-market `price`

| Field | Value |
| --- | --- |
| **Decision** | **Limit:** user price. **Market / MarketWithProtection:** send **`price = 0`** unless Fubon SDK docs specify another sentinel; adapter rejects non-limit user prices. |
| **Paper test** | **Required:** one paper order per price type. |

### B.2 Market pre-open

| Field | Value |
| --- | --- |
| **Decision** | Market and MWP allowed only in **continuous trading** per `ITradingCalendar` + REQ-000 sessions; pre-open / trial: **Denied**. MWP pre-open: denied (existing REQ text). |

### B.3 Tick and limit prices

| Field | Value |
| --- | --- |
| **Decision** | Tick from REQ-000 `tickTable`. Daily limit up/down from `priceLimits` on instrument config (updated daily) or broker reference API — **one source** must be configured per product; missing limits → deny new limit orders. |

### B.4 Status 90 on cancel

| Field | Value |
| --- | --- |
| **Decision** | **Unknown** + query (same as timeout); after query map to Accepted / PartiallyFilled / Filled; never Rejected from cancel path alone. |

### B.5 Expired

| Field | Value |
| --- | --- |
| **Decision** | **Not** from broker status. **`TradingCalendar` session end** posts `SessionExpired` for **ROD** open orders (Leaves→Closed). IOC/FOK remainder via status **40** → Canceled, not Expired. Night end uses next **TradingDate** rules. |
| **Code** | `OrderStimulus.SessionExpired`, `ExecutionEngine.ExpireRodOrdersAtSessionEnd` |

### B.6 `afterLot`

| Field | Value |
| --- | --- |
| **Decision** | Treat as **remaining effective lots (excludes filled)** for reconciliation only; **never** derive `LeavesQty` from `afterLot`. |
| **Paper test** | **Required:** one partial fill observation. |

### B.7 Fill deduplication key

| Field | Value |
| --- | --- |
| **Decision** | Keep `date + branchNo + account + orderNo + filledNo`. Paper-verify: night `date`, `filledNo` scope, `orderNo` reuse across sessions. |

### B.8 `isSuccess = false` messages

| Field | Value |
| --- | --- |
| **Decision** | Broker API primary (REQ-002 §3.0). Rejected only for `status` / `errorMessage` documented in `docs/integrations/*-execution.md` §3 and §6. All other messages or absent responses → **Unknown**. `rejectMessages.confirmed[]` may mirror approved integration rows only, not authorize new rejection strings. |

### B.9 Order not found on query

| Field | Value |
| --- | --- |
| **Decision** | **3** queries at **500ms, 1s, 2s** (respect account query 5/s); still missing → alert, remain **Unknown**, halt new orders. |

### B.10 Rate limits: cancel vs query

| Field | Value |
| --- | --- |
| **Decision** | `CancelOrder` → **order rate** (50/s); `GetOrderResults*` → **account query** (5/s) until Fubon doc states otherwise. |

### B.11 AC-18 over-fill

| Field | Value |
| --- | --- |
| **Decision** | Do not clip fills; position = Σ fills; flag data anomaly if Σ fill &gt; order qty; halt new orders for instrument; force reconcile. |

### B.12 REQ-002 §8 paper checklist

Merged into [fubon-paper-evidence.md](../testing/fubon-paper-evidence.md).

---

## C. Position management (REQ-003)

### C.1 FIFO vs broker

| Field | Value |
| --- | --- |
| **Decision** | FIFO for **internal** cost and realized PnL display; **broker query** is authoritative for margin and official PnL; mismatch → halt per REQ. |

### C.2 Symbol mapping

| Field | Value |
| --- | --- |
| **Decision** | `brokerSymbols.order`, `report`, `marketData`, `position` in [`instruments.taifex.json`](../config/instruments.taifex.json). Live requires all set and `verified: true`. |

### C.3 Reconcile with in-flight fills

| Field | Value |
| --- | --- |
| **Decision** | Order: flush ingress → `GetOrderResults` + `FilledHistory` → `QuerySinglePosition`. In-flight: Unknown, PendingSubmit/PendingCancel, or `FilledQty` ≠ broker `filledLot`. Position match within **one query cycle (&lt;2s)** else halt. |

---

## D. Risk management (REQ-004)

### D.1 Limit values

| Field | Value |
| --- | --- |
| **Decision** | All numeric limits from versioned JSON validated by [`risk.limits.schema.json`](../config/risk.limits.schema.json). Live **refuses start** if required fields missing. Example values only in `risk.limits.paper.example.json` (**non-binding**). |

### D.2 Margin API cadence

| Field | Value |
| --- | --- |
| **Decision** | Background poll **30s**; cache TTL **30s**; new order reads cache; deny if estimated margin &gt; `equity * marginUtilizationMaxPct/100`. |

### D.3 Kill switch auto-flatten

| Field | Value |
| --- | --- |
| **Decision** | **MVP: `killSwitch.autoFlatten = false`** (halt new orders; allow cancel/reduce-only). Phase 2 may enable via config. |

---

## E. Futures rollover (REQ-006)

### E.1 Roll trigger

| Field | Value |
| --- | --- |
| **Decision** | Default `TradingDaysBeforeExpiry` with **N = 2** trading days per product `rolloverRule` in instrument config (not hard-coded). |

### E.2 Volume cross

| Field | Value |
| --- | --- |
| **Decision** | Phase 2 enum `VolumeCross`; not MVP. |

### E.3 Fubon 1!/2!/3!

| Field | Value |
| --- | --- |
| **Decision** | **Do not** use for backtest catalog until explicitly verified; research continuous series from outright bars only (ADR-004). |

---

## F. Architecture ADRs

### F.1 Calendar sources

| Field | Value |
| --- | --- |
| **Decision** | Versioned bundle: `instruments.taifex.json` (`contractCalendar`) + [`taifex-holidays-YYYY.json`](../config/taifex-holidays-2026.json). Live refuses when active contract `verified: false`. |

### F.2 ADR-002 ingress latency

| Field | Value |
| --- | --- |
| **Decision** | Operational SLA: ingress age **&gt; 500ms** WARN, **&gt; 2000ms** CRITICAL and halt new orders. See `CoreIngressSla`. |

### F.3 ADR-006 storage

| Field | Value |
| --- | --- |
| **Decision** | **SQLite** for MVP append-only journal (single account, single host). |

---

## External reference

- NautilusTrader bar timestamps and execution: [Bar-based execution](https://nautilustrader.io/docs/latest/concepts/backtesting/bar-execution/), [Data concepts](https://nautilustrader.io/docs/latest/concepts/data/).
- Fubon API index: https://www.fbs.com.tw/TradeAPI/llms.txt