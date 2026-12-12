# QuantTrading Test Plan

**Status:** Approved v1.0\
**Approved:** 2026-12-12 (Asia/Taipei)\
**Purpose:** Establish correctness, determinism, safety, integration,
and performance validation for the trading engine.

## 1. Testing principles

1.  Test business invariants before UI behavior.
2.  Every bug fix adds a regression test.
3.  Order state transitions and fill accounting require exhaustive
    tests.
4.  Backtest determinism is a release gate.
5.  External adapters use contract tests and recorded fixtures.
6.  Performance tests use representative captured or generated
    workloads.
7.  Fault injection is mandatory before live trading.
8.  A passing unit-test suite does not establish production readiness.

## 2. Test projects and tools

Recommended:

-   xUnit for unit and integration tests.
-   FluentAssertions or equivalent assertion library.
-   NSubstitute or Moq for test doubles.
-   BenchmarkDotNet for microbenchmarks.
-   `dotnet test` in CI.
-   Optional architecture tests using ArchUnitNET or custom
    assembly-reference checks.

Test project layout:

``` text
tests/
├── QuantTrading.Domain.Tests/
├── QuantTrading.Core.Tests/
├── QuantTrading.Execution.Tests/
├── QuantTrading.Risk.Tests/
├── QuantTrading.Backtest.Tests/
├── QuantTrading.Integration.Tests/
└── QuantTrading.Performance.Tests/
```

## 3. Unit tests

### 3.1 Domain

-   Instrument identifier validation.
-   Tick-size and quantity precision validation.
-   Price/quantity rounding.
-   Bar OHLCV invariants.
-   Timestamp and interval boundaries.
-   Order request validation.
-   Continuous-contract mapping rules.
-   Serialization round-trip and schema version handling.

### 3.2 Core

-   Message bus publish/subscribe behavior.
-   Subscription disposal.
-   Event sequence monotonicity.
-   FIFO ordering for accepted messages.
-   Core-thread ownership enforcement.
-   Handler exception policy.
-   Shutdown while messages are queued.
-   Bounded queue overflow behavior.

### 3.3 Data Engine

-   Quote/trade routing.
-   Duplicate and out-of-order message handling.
-   Source sequence gap detection.
-   Tick-to-bar aggregation.
-   Session boundary handling.
-   Late tick policy.
-   Closed-bar emission exactly once.
-   Historical and live aggregation parity.

### 3.4 Execution

Test every allowed and forbidden order-state transition.

Required cases:

-   Submit accepted.
-   Submit rejected.
-   Partial fill then full fill.
-   Partial fill then cancel.
-   Fill during pending cancel.
-   Cancel rejected.
-   Modify accepted/rejected.
-   Duplicate order event.
-   Duplicate fill.
-   Unknown outcome after timeout.
-   Reconciliation resolves unknown order.
-   Restart with working orders.

### 3.5 Risk

-   Trading disabled.
-   Maximum order quantity.
-   Maximum position.
-   Available margin boundary.
-   Price outside allowed band.
-   Invalid tick size.
-   Closed session.
-   Unknown instrument.
-   Duplicate command/idempotency key.
-   Risk limit changed while strategy is running.

### 3.6 Portfolio

-   Opening long and short positions.
-   Increasing and reducing positions.
-   Reversal through zero.
-   Partial fills.
-   Realized and unrealized PnL.
-   Fees and multipliers.
-   Close-today/close-yesterday policy where applicable.
-   Broker snapshot reconciliation.
-   Fill correction/bust if supported.

## 4. Contract tests

Every adapter must pass shared contract tests for:

-   Connect/disconnect lifecycle.
-   Subscription behavior.
-   Normalized timestamps.
-   Instrument mapping.
-   Order mapping.
-   Error mapping.
-   Execution event mapping.
-   Duplicate and reconnect behavior.
-   Query results and reconciliation semantics.

Use recorded fixtures from a simulator or approved test environment. Do
not rely solely on live market sessions for repeatable tests.

## 5. Integration tests

Minimum end-to-end paths:

### Backtest path

`CSV/Parquet -> DataCatalog -> DataEngine -> Strategy -> Risk -> Execution -> SimulatedVenue -> Fill -> Portfolio -> Report`

### Simulation path

`Live/Replay Market Data -> DataEngine -> Strategy -> Risk -> Execution -> SimulatedVenue -> Portfolio`

### Live adapter path (before production)

`Broker Adapter -> Normalized Event -> Core -> Execution/Portfolio/Cache`

Use a broker test environment or controlled simulator. Validate that the
adapter cannot bypass Risk Engine.

## 6. Deterministic tests

Given identical:

-   Historical data files and manifest.
-   Instrument metadata.
-   Strategy build and parameter snapshot.
-   Initial account state.
-   Fee/slippage/fill models.
-   Rollover configuration.
-   Random seed.

The engine must produce identical:

-   Order decisions.
-   Order state transitions.
-   Fill sequence and quantities.
-   Position snapshots.
-   PnL and equity curve.
-   Risk decisions.

Any intentionally nondeterministic field must be excluded and
documented.

## 7. Backtest correctness

-   Compare bar aggregation against an independent reference
    implementation.
-   Test no look-ahead bias.
-   Test signal evaluation timing on non-trial trade ticks (`OnTrade`).
-   Test tick fill rules and REQ-005 anti look-ahead (same-tick submit).
-   Test market and limit fill rules.
-   Test partial-fill assumptions if supported.
-   Test fees and slippage independently.
-   Test session breaks and holidays.
-   Test continuous-futures roll dates.
-   Test no price adjustment for MVP continuous series.
-   Verify actual execution instrument maps to the correct individual
    expiry contract.
-   Verify backtest manifest captures all data and model versions.

The MVP should begin with transparent, documented fill assumptions. Do
not imply that a tick-based fill model reproduces queue position or real
exchange microstructure.

## 8. Fault injection

Inject:

-   Market-data disconnect.
-   Broker disconnect.
-   API timeout before response.
-   API timeout after broker acceptance.
-   Duplicate order report.
-   Duplicate fill report.
-   Missing execution report.
-   Out-of-order market-data event.
-   Order-book sequence gap.
-   Persistence write failure.
-   Full ingress queue.
-   Process restart with working orders.
-   Account snapshot mismatch.
-   Invalid or stale market data.

Expected outcomes must be specified: reject, pause, safe mode,
reconcile, retry, or recover. Never use an unbounded automatic retry for
order submission.

## 9. Performance tests

Measure on a documented machine and build configuration:

-   Events processed per second.
-   Median, p95, p99, and maximum event dispatch latency.
-   Queue depth and time-in-queue.
-   Strategy callback duration.
-   Order command processing latency.
-   Allocations per event.
-   GC frequency and pause duration.
-   CPU and memory under sustained load.
-   Recovery time after reconnect/replay.

Workloads should include:

-   One-minute bars for several instruments.
-   Realistic tick rates.
-   Bursty quote traffic.
-   Trade ticks.
-   Order-book deltas if implemented.
-   Mixed market-data and execution events.

Set performance acceptance thresholds only after a baseline run on
target hardware. Do not optimize with unsafe code or custom lock-free
structures until profiling identifies a bottleneck.

## 10. Architecture tests

Enforce:

-   Domain has no project references.
-   Core does not reference Desktop or broker adapters.
-   Backtest does not reference live broker SDKs.
-   Strategy cannot reference adapter implementations.
-   Desktop depends on Application, not internal engine implementation.
-   No circular project references.
-   All public adapter contracts have contract tests.

## 11. MVP acceptance gates

MVP is accepted only when:

1.  CSV import validates and reports malformed rows.
2.  Parquet/catalog readback matches imported data.
3.  One-minute bars match the reference data.
4.  Continuous-futures mapping follows configured trading-day rollover
    rules.
5.  No back-adjustment is applied in MVP.
6.  The EMA strategy produces reproducible signals.
7.  Market and limit simulated orders follow documented fill rules.
8.  Risk limits reject invalid orders.
9.  Partial fills and terminal order states are accounted for correctly.
10. Fees, slippage, PnL, and drawdown reconcile to hand-calculated test
    cases.
11. Repeated runs with identical inputs produce identical results.
12. The desktop application can configure, run, stop, and inspect a
    backtest without blocking the core.
13. All required unit, integration, and architecture tests pass.

## 12. Live-readiness gates (not MVP)

Before enabling real order entry:

-   Broker adapter contract tests pass.
-   Order-state mapping is reviewed against broker documentation and
    observed test responses.
-   Unknown submission outcomes reconcile correctly.
-   Fill deduplication is durable.
-   Restart recovery is tested with working orders and open positions.
-   Account and position reconciliation is verified.
-   Risk limits and emergency disable are tested.
-   Persistence failure behavior is defined.
-   Operational logs and alerts are available.
-   A simulation/shadow period is completed.
-   Release approval is documented.

## 13. Test data management

Maintain versioned fixtures for:

-   Instrument master.
-   Trading calendar and expiry dates.
-   Quote/trade/bar samples.
-   Order lifecycle transcripts.
-   Broker error responses.
-   Reconnect and reconciliation scenarios.
-   Fee/margin schedules.

Every backtest result should reference immutable data and configuration
manifests so it can be reproduced later.
