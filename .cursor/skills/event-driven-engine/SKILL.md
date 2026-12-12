---
description: Design and implement QuantTrading's serialized event loop,
  message channels, event ordering, deterministic processing, and safe
  asynchronous I/O boundaries.
name: event-driven-engine
---

# QuantTrading Event-Driven Engine Skill

## Mission

Preserve deterministic, ordered processing of trading events while
allowing asynchronous market-data and broker I/O. The core trading state
must have a single, explicit owner.

## Required context

Read: - `docs/ARCHITECTURE.md` - `docs/EVENT_SPECIFICATION.md` -
`docs/INTERFACES.md` - `docs/DOMAIN_MODEL.md` Also inspect the existing
event loop and message definitions before changing them.

## Core invariants

1.  A single serialized Trading Core execution context owns
    authoritative mutable trading state.
2.  External callbacks and background I/O workers must not directly
    mutate core state.
3.  Workers normalize external data into internal messages, then publish
    those messages to the core queue.
4.  Every accepted core message receives or participates in a monotonic
    sequence/order policy as specified by the event contract.
5.  Preserve source timestamps and receive timestamps where relevant; do
    not conflate exchange time, broker time, local receive time, and
    core processing time.
6.  Order, fill, cancellation, risk, and account events are
    correctness-critical. Never silently drop them.
7.  Queue capacity, backpressure, shutdown, and failure behavior must be
    explicit.
8.  Deterministic replay must not depend on wall-clock timing, thread
    scheduling, or unordered collection iteration.

## Message design

-   Use explicit message types rather than loosely structured
    dictionaries or untyped `object` payloads.
-   Include instrument/account/order identifiers required for routing
    and audit.
-   Distinguish market-data updates from order lifecycle and account
    updates.
-   Validate external payloads at the adapter boundary.
-   Preserve broker/exchange identifiers for traceability while keeping
    vendor-specific SDK objects out of core messages.
-   Make duplicate handling explicit; do not assume an upstream source
    emits each event exactly once.

## Channel and event-loop rules

-   Use `System.Threading.Channels` where appropriate and follow the
    architecture's bounded-channel policy.
-   Define what happens when a queue is full: wait/backpressure, reject,
    or controlled fault. Do not silently discard.
-   Do not block the event-loop thread on network, disk, UI, or broker
    SDK I/O.
-   Avoid multiple consumers for a queue when strict total ordering is
    required.
-   Define shutdown semantics: stop accepting new work, drain or
    deliberately terminate queued work, persist/reconcile as required,
    and release resources.
-   Do not create one task per market tick or message without a measured
    need and a bounded concurrency policy.

## Determinism and replay

-   Use an injected clock or explicit event timestamps for
    time-dependent logic.
-   Make ordering tie-breakers deterministic.
-   Record enough normalized input and sequence metadata to reproduce a
    run.
-   Keep replay processing independent from live network clients.
-   Add tests that replay the same event stream multiple times and
    compare resulting orders, fills, positions, and PnL.

## Required tests

-   FIFO/order guarantees for the specified queue.
-   Queue-full/backpressure behavior.
-   Shutdown while messages are queued.
-   Duplicate and out-of-order external messages.
-   Concurrent producers with deterministic core ownership.
-   Replay equivalence across repeated runs.
-   Fault propagation from worker to application supervision.

## Avoid

-   Direct state mutation inside broker callbacks.
-   `async void` except unavoidable UI event handlers.
-   Unbounded queues for sustained market-data streams without a
    documented capacity strategy.
-   Dropping fills or order-state messages to protect throughput.
-   Assuming timestamps alone establish a total order.
