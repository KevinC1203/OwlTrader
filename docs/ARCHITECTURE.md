# QuantTrading Architecture Specification

**Status:** Draft v1.0\
**Scope:** Native C#/.NET single-process desktop quantitative trading
platform.\
**Strategy runtime:** C# in MVP; Python integration is explicitly
deferred.

## 1. Goals

QuantTrading is a modular trading engine supporting historical
backtesting, simulated execution, and live execution through replaceable
adapters. The same domain model, strategy contract, event semantics,
risk checks, portfolio accounting, and execution state machine must be
used across modes.

Primary goals:

-   Deterministic, event-driven trading core.
-   One process with a serialized state-owning core event loop.
-   Background asynchronous I/O for market data, broker connectivity,
    persistence, and logging.
-   Pluggable market-data and execution adapters.
-   Historical data catalog with CSV import and Parquet storage.
-   Windows desktop application, separated from the engine.
-   C# strategy runtime in MVP; Python strategy runtime in a later
    phase.

Non-goals for MVP:

-   Distributed/multi-process engine.
-   Multi-user server platform.
-   Full charting workstation replacement.
-   HFT-grade lock-free infrastructure before measurement.
-   Python runtime or Python package environment.
-   Multi-broker production certification.

## 2. Architectural principles

1.  **Domain-first:** domain types and event contracts are independent
    of infrastructure.
2.  **Ports and adapters:** engine modules depend on abstractions, not
    broker SDKs or UI frameworks.
3.  **Single-writer core:** all authoritative trading-state mutations
    occur on the Trading Core thread.
4.  **Shared kernel:** Backtest, Simulation, and Live use the same core
    contracts and state transition logic.
5.  **Deterministic replay:** events have timestamps and monotonic
    sequence numbers; the same ordered input and configuration should
    produce the same result.
6.  **Explicit lifecycle:** components expose predictable start, stop,
    connect, disconnect, and fault behavior.
7.  **Risk before execution:** all strategy-originated order requests
    pass through centralized risk validation.
8.  **No hidden I/O:** core callbacks must not perform blocking network,
    disk, or UI operations.
9.  **Measure before optimizing:** use profiling and representative
    workloads before introducing unsafe code, custom lock-free queues,
    or pooling.
10. **Broker-neutral core:** broker-specific semantics remain inside
    `Adapters.*`.

## 3. Runtime topology

The application runs as one operating-system process.

### 3.1 Trading Core thread

The Trading Core thread owns and serializes mutations to:

-   Order state and order cache.
-   Fill processing and deduplication.
-   Position and portfolio state.
-   Account state used by risk decisions.
-   Strategy lifecycle and callbacks.
-   Deterministic event dispatch.

The core processes commands and events in a defined order. Core
callbacks must be bounded and must not block on I/O.

### 3.2 Background workers

Background workers may:

-   Receive and decode market-data messages.
-   Call broker APIs.
-   Persist event journals and historical data.
-   Write logs and telemetry.
-   Perform non-authoritative queries and UI projection updates.

Workers submit normalized messages to the core ingress queue. They must
not directly mutate authoritative trading state.

### 3.3 Queue policy

Queue policies are message-class-specific:

  -----------------------------------------------------------------------
  Message class                       Default policy
  ----------------------------------- -----------------------------------
  Order, fill, cancel, reject,        Lossless; preserve ordering; detect
  account events                      gaps

  Order-book deltas                   Lossless; detect sequence gaps and
                                      require snapshot recovery

  Trade ticks                         Lossless by default

  Quote updates                       Lossless by default; optional
                                      coalescing only when strategy
                                      semantics explicitly allow it

  UI projections                      May coalesce or throttle

  Diagnostics/logs                    Bounded queue with explicit
                                      overflow policy
  -----------------------------------------------------------------------

Queue overflow must never silently discard an order or fill event. A
critical queue overflow transitions the system to a faulted or safe
state and raises an operational alert.

## 4. Logical component model

### 4.1 Domain

Contains instruments, market data, orders, fills, positions, accounts,
money/price/quantity types, events, and enums. It has no dependency on
other QuantTrading projects.

### 4.2 Abstractions

Contains ports and contracts implemented by engines and adapters,
including clock, market-data client, execution client, catalog,
strategy, and views.

### 4.3 Core

Contains Kernel, event loop, message bus, lifecycle orchestration,
command dispatch, sequence assignment, and core-thread access checks.

### 4.4 Cache

Contains authoritative in-memory views of instruments, market data,
orders, fills, positions, and accounts. Mutations are restricted to
core-owned handlers.

### 4.5 DataEngine

Routes market data, manages subscriptions, validates
sequence/timestamps, and aggregates bars from ticks where configured.

### 4.6 Execution

Owns order commands, order state machine, execution reports, fill
deduplication, and reconciliation workflows. It calls an
`IExecutionClient` through an asynchronous adapter boundary.

### 4.7 Risk

Validates order requests against trading state, account constraints,
position limits, instrument rules, session rules, and configured limits.
Risk decisions are auditable.

### 4.8 Portfolio

Processes fills and account updates to calculate positions, average
prices, realized/unrealized PnL, fees, equity, and margin views. Exact
accounting conventions are instrument- and broker-configurable.

### 4.9 Strategy

Defines strategy lifecycle, strategy context, strategy manager, and C#
strategy implementations. Strategies interact with the engine only
through constrained context interfaces.

### 4.10 Backtest

Provides historical clock, historical data playback, simulated venue,
fill model, fee model, slippage model, and result collection. It must
use the same order/risk/portfolio contracts as live mode.

### 4.11 Live

Composes the shared engines with live clock and live adapters. It
manages startup sequencing, recovery, reconnect, reconciliation, and
safe shutdown.

### 4.12 Adapters

Translate external broker or data-provider messages to/from internal
domain contracts. Adapter projects must not become dependencies of
Domain, Core, Risk, Portfolio, Strategy, or Backtest.

### 4.13 DataCatalog and Persistence

DataCatalog manages historical instruments and market-data files.
Persistence manages event journal, configuration snapshots, and durable
application state. Historical market-data storage and live event
journaling are distinct responsibilities.

### 4.14 Application and Desktop

Application exposes use-case services and read models. Desktop is a
WPF/MVVM client. UI commands call Application services; UI never calls
broker SDKs or mutates engine caches.

### 4.15 TradingCalendar

Authoritative **trading-day and session** logic for Taiwan futures (and
configured overseas feeds where applicable). Responsibilities include:

- Trading day vs calendar day and **which trading date** owns night
  session bars and orders.
- Exchange holidays, special sessions, and session open/close boundaries.
- DST rules only where overseas instruments or data sources require them.
- Inputs to rollover rules (trading days before expiry, not calendar
  days alone).

Risk, Execution, DataEngine, Backtest, Strategy, and adapters **consume**
`ITradingCalendar` (or equivalent port). They must not embed independent
trading-day calculations. Calendar data sources and update policy are
versioned configuration; unresolved `[TBD]` calendar sources block start.

### 4.16 DataValidation

Validates historical and imported market data **before** backtests and
research runs treat data as authoritative. Minimum checks include
duplicate bars, gaps, timestamp ordering, invalid prices, volume
anomalies, contract expiry consistency, and rollover/continuous-series
alignment. Produces structured reports (errors/warnings); does not silently
repair data without an explicit, documented policy. Used by DataCatalog
import and Backtest startup; live adapters may use a subset for sanity
checks at the edge.

## 5. Solution layout

``` text
QuantTrading.sln
├── src/
│   ├── QuantTrading.Domain/
│   ├── QuantTrading.Abstractions/
│   ├── QuantTrading.Core/
│   ├── QuantTrading.Cache/
│   ├── QuantTrading.DataEngine/
│   ├── QuantTrading.Execution/
│   ├── QuantTrading.Risk/
│   ├── QuantTrading.Portfolio/
│   ├── QuantTrading.Strategy/
│   ├── QuantTrading.Backtest/
│   ├── QuantTrading.Live/
│   ├── QuantTrading.Adapters.Fubon/
│   ├── QuantTrading.DataCatalog/
│   ├── QuantTrading.DataValidation/
│   ├── QuantTrading.TradingCalendar/
│   ├── QuantTrading.Persistence/
│   ├── QuantTrading.Application/
│   └── QuantTrading.Desktop/
├── tests/
│   ├── QuantTrading.Domain.Tests/
│   ├── QuantTrading.Core.Tests/
│   ├── QuantTrading.Execution.Tests/
│   ├── QuantTrading.Risk.Tests/
│   ├── QuantTrading.TradingCalendar.Tests/
│   ├── QuantTrading.DataValidation.Tests/
│   ├── QuantTrading.Backtest.Tests/
│   ├── QuantTrading.Integration.Tests/
│   └── QuantTrading.Performance.Tests/
├── docs/
│   ├── ARCHITECTURE.md
│   ├── DOMAIN_MODEL.md
│   ├── INTERFACES.md
│   ├── EVENT_SPECIFICATION.md
│   └── TEST_PLAN.md
└── AGENTS.md
```

`Adapters.Fubon` is an optional integration project, not part of the
broker-neutral core. Additional adapters can be added without changing
core contracts.

## 6. Dependency direction

-   Domain has no project references.
-   Abstractions references Domain only.
-   Core references Domain and Abstractions.
-   Cache references Domain.
-   DataEngine references Domain, Abstractions, and Cache.
-   Execution references Domain, Abstractions, and Cache.
-   Risk references Domain and the minimum required read
    abstractions/cache views.
-   Portfolio references Domain and Cache.
-   Strategy references Domain and Abstractions.
-   TradingCalendar references Domain and Abstractions; exposes calendar
    ports only (no broker SDKs).
-   DataValidation references Domain; DataCatalog and Backtest depend on
    DataValidation for import/run gates, not the reverse.
-   Backtest and Live compose shared engines and depend on their
    contracts.
-   Broker adapters reference Domain and Abstractions, never Backtest or
    Desktop.
-   Application composes runtime services and exposes use cases.
-   Desktop references Application, not broker adapters or engine
    internals.

Avoid circular references. Where composition is needed, use constructor
injection in the Application/host composition root.

## 7. Operating modes

### Backtest

Uses historical data, deterministic clock, simulated venue, configurable
fill/fee/slippage models, and the same strategy contract.

### Simulation

Uses live or replayed market data with simulated execution. It is used
for integration validation before live trading.

### Live

Uses live clock, market-data adapter, execution adapter, and
reconciliation. Live mode must start in a non-trading state until
account, positions, open orders, market-data subscriptions, and risk
configuration are validated.

## 8. Lifecycle and recovery

Recommended lifecycle:

`Created -> Configured -> Starting -> Ready -> Running -> Stopping -> Stopped`

Fault conditions may transition to `Degraded` or `Faulted`. A faulted
engine must not accept new strategy orders unless an explicit recovery
policy permits it.

Live startup sequence:

1.  Load configuration and instrument definitions.
2.  Connect broker session.
3.  Query account, positions, and open orders.
4.  Reconcile local state with broker state.
5.  Establish market-data subscriptions and validate freshness.
6.  Load and validate risk limits.
7.  Enable strategy execution only after all required checks pass.

On reconnect, do not blindly resend orders with unknown submission
outcomes. Query broker state and reconcile first.

## 9. Desktop boundary

WPF/MVVM is the initial desktop choice. The desktop application consumes
Application services and read-only projections. UI refresh frequency may
be throttled independently of core event frequency. A slow chart or grid
must never block the Trading Core.

## 10. Technology baseline

-   .NET 10 LTS (verify SDK/runtime availability at implementation
    time).
-   C#.
-   WPF + MVVM.
-   `System.Threading.Channels` for bounded ingress queues where
    appropriate.
-   xUnit for tests.
-   Serilog for structured logging.
-   Parquet for historical data storage.
-   CSV import for MVP.
-   Dependency injection at the composition root.

Third-party package versions must be pinned and reviewed. Do not add a
package solely because an AI agent prefers it.

## 11. Performance and reliability

Initial implementation prioritizes correctness and observability.
Establish baselines for event throughput, queue depth, callback latency,
allocations, GC pauses, and long-run memory stability. Use `Span<T>`,
`Memory<T>`, `ArrayPool<T>`, and unsafe code only when measurement
demonstrates a need.

## 12. MVP boundary

MVP includes:

-   One or more Taiwan futures instruments, starting with TX futures.
-   One-minute bars from CSV/Parquet.
-   Continuous-contract mapping with configurable rollover rule.
-   C# EMA strategy.
-   Market and limit simulated orders.
-   Basic risk limits.
-   Fees, slippage, positions, PnL, and backtest report.
-   Minimal desktop screens for configuration, run control, trades, and
    results.

MVP excludes Python runtime, production live trading, advanced
order-book simulation, distributed execution, and a full charting
workstation.

## 13. Architecture decision index

Former open design items are **owned** by the following ADR/REQ
documents. Implement against those specs; do not re-decide in code without
a new ADR.

| Topic | Owner |
| --- | --- |
| Instrument identifier (`InstrumentId`) | [REQ-000](requirements/REQ-000-instrument-spec.md) |
| Exchange calendar and session boundaries | [ADR-009](decisions/ADR-009-trading-calendar.md), versioned config |
| Price/quantity precision, tick tables | [ADR-003](decisions/ADR-003-decimal-arithmetic.md), [REQ-000](requirements/REQ-000-instrument-spec.md) |
| Taiwan fee, tax, margin, settlement | [REQ-000](requirements/REQ-000-instrument-spec.md), [REQ-003](requirements/REQ-003-position-management.md); margin query via adapter contract |
| Broker order mapping, idempotency, FillId dedup | [ADR-007](decisions/ADR-007-broker-adapter-boundary.md), [ADR-008](decisions/ADR-008-execution-reconciliation.md), [REQ-002](requirements/REQ-002-order-management.md) §4 |
| Bar timestamp convention | [REQ-001](requirements/REQ-001-market-data.md), `runtime.barTimestampConvention` |
| Continuous roll and holidays | [ADR-004](decisions/ADR-004-unadjusted-continuous.md), [REQ-006](requirements/REQ-006-futures-rollover.md), [ADR-009](decisions/ADR-009-trading-calendar.md) |
| Persistence, journal, RPO/RTO | [ADR-006](decisions/ADR-006-persistence-recovery.md), [ADR-010](decisions/ADR-010-data-integrity-crash-policy.md) |
| Live adapter threading and cache ownership | [ADR-002](decisions/ADR-002-event-loop.md), [ADR-007](decisions/ADR-007-broker-adapter-boundary.md) |

Full ADR index: [docs/decisions/README.md](decisions/README.md).
