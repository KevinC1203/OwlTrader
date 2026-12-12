---
description: Plan and implement unit, integration, deterministic replay,
  fault-injection, and performance tests for QuantTrading's
  correctness-sensitive trading engine.
name: trading-system-testing
---

# QuantTrading Trading System Testing Skill

## Mission

Test trading invariants and failure modes, not just whether methods
return expected values. Favor reproducible tests that expose state,
timing, and concurrency defects.

## Required context

Read: - `docs/TEST_PLAN.md` - `docs/DOMAIN_MODEL.md` -
`docs/EVENT_SPECIFICATION.md` - `docs/INTERFACES.md` Inspect the
existing test framework, fixtures, and naming conventions.

## Test pyramid

1.  **Unit tests:** value objects, calculations, validation, indicators,
    state transitions.
2.  **Component tests:** event loop, risk engine, portfolio accounting,
    fill simulator, data catalog.
3.  **Integration tests:** adapter contract mapping, persistence,
    application wiring, replay pipeline.
4.  **End-to-end tests:** representative workflow from historical data
    through strategy, orders, fills, and report.
5.  **Performance tests:** measured workloads with explicit throughput,
    latency, allocation, and queue-depth metrics.

Keep most tests fast and deterministic. Use external services only in
explicitly marked integration tests.

## Trading invariants

Test and assert: - Filled quantity is consistent with execution
records. - Duplicate fills do not change position or PnL twice. - Leaves
quantity and cumulative quantity follow the order model. - Position
changes reconcile with fills and position effects. - Cash, fees,
realized PnL, and unrealized PnL reconcile. - Risk-rejected orders never
reach the broker dispatch boundary. - Synthetic continuous instruments
are never submitted as tradable contracts. - Event sequence and replay
output are deterministic under the documented policy. - A broker timeout
does not trigger an unsafe blind duplicate submission.

## Failure and race testing

Include scenarios for: - Duplicate and out-of-order market-data
messages. - Duplicate broker acknowledgements and executions. - Partial
fill during pending cancellation. - Fill racing with cancel
acknowledgement. - Broker disconnect/reconnect and stale session
state. - Timeout with unknown order status. - Queue full/backpressure. -
Worker exception and controlled application shutdown. - Persistence
failure at critical state boundaries. - Restart followed by
order/account reconciliation.

Use deterministic fake clocks, fake adapters, controlled task
completion, and explicit event sequences. Avoid sleep-based tests where
synchronization primitives can make ordering deterministic.

## Test data

-   Use small, hand-verifiable fixtures for financial calculations.
-   Keep test timestamps, time zones, trading sessions, and contract
    expiry metadata explicit.
-   Avoid dependence on the machine's current date/time or local
    culture.
-   Make random tests use fixed seeds and report the seed on failure.
-   Do not embed real account identifiers, credentials, or sensitive
    customer data.

## Performance testing

Use BenchmarkDotNet or the repository's approved harness for
microbenchmarks. Use realistic message distributions for load tests.
Measure: - Events/messages processed per second. - Median and tail
processing latency (p95/p99 where useful). - Allocations and GC
activity. - Queue depth and backpressure. - CPU utilization under
representative workloads.

Do not make a performance test flaky by asserting a universal wall-clock
threshold on shared CI hardware. Keep correctness gates separate from
environment-sensitive benchmark reporting.

## Completion gate

Before declaring a change complete: 1. Build the solution or all
affected projects. 2. Run targeted tests. 3. Run the broader test suite
when feasible. 4. Inspect test output for skipped, flaky, or
inconclusive tests. 5. State exactly what was run and what was not run.
6. Summarize remaining risks and missing coverage.

## Avoid

-   Tests that only verify mocks were called while ignoring resulting
    state.
-   Arbitrary `Task.Delay` to "make races happen".
-   Hidden dependence on wall-clock time, locale, or machine
    configuration.
-   Treating a green build as proof of trading correctness.
