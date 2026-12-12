---
description: "Apply reliable modern C# and .NET engineering practices in
  QuantTrading, including async correctness, nullability, diagnostics,
  resource ownership, and performance discipline."
name: csharp-engineering
---

# QuantTrading C# Engineering Skill

## Mission

Produce maintainable, testable C# code for a correctness-sensitive
trading application. Prefer explicit behavior and simple designs over
clever or premature optimization.

## Required context

Read the relevant project code and `AGENTS.md`. For changes affecting
system design, also read the five files under `docs/`: -
`ARCHITECTURE.md` - `DOMAIN_MODEL.md` - `INTERFACES.md` -
`EVENT_SPECIFICATION.md` - `TEST_PLAN.md`

## Coding standards

1.  Target the repository's configured .NET version. Do not silently
    upgrade frameworks or packages.
2.  Enable nullable reference types and treat nullability warnings as
    issues to resolve, not suppress casually.
3.  Use `decimal` or the domain's fixed-point representation for money,
    prices, fees, margin, and realized/unrealized PnL. Do not use
    `double` for financial accounting.
4.  Use `double` only where appropriate for indicators/statistical
    calculations, and document conversion boundaries.
5.  Use explicit types for domain concepts: instrument identifiers,
    quantities, prices, timestamps, order IDs, and client/broker IDs
    should not be interchangeable strings or primitive values where the
    domain model provides value objects.
6.  Prefer immutable records/value objects for messages and data that
    should not change after publication.
7.  Keep methods small and cohesive. Make state transitions explicit and
    validate inputs at boundaries.
8.  Avoid broad `catch (Exception)` blocks that hide failures. Catch
    only when the code can add context, recover, translate, or safely
    terminate.
9.  Never swallow exceptions in order submission, cancellation, fill
    processing, risk checks, or persistence.
10. Use `CancellationToken` in asynchronous APIs and propagate it
    through I/O operations.
11. Do not use `.Result`, `.Wait()`, or sync-over-async in UI or
    asynchronous execution paths.
12. Dispose `IDisposable`/`IAsyncDisposable` resources
    deterministically. Make ownership clear.
13. Use dependency injection at application boundaries; avoid service
    locator and static mutable service state.
14. Use structured logging. Do not log passwords, API secrets, account
    credentials, or unnecessary personal data.
15. Avoid unnecessary allocations in hot paths, but benchmark before
    introducing pooling, unsafe code, custom lock-free structures, or
    complex memory management.

## Async and concurrency

-   Distinguish I/O concurrency from trading-state ownership.
-   Do not mutate authoritative order, fill, position, account, or
    strategy state from arbitrary callbacks or worker threads.
-   Background tasks should normalize external input and publish
    messages to the designated core queue.
-   Use bounded queues where required by the architecture; define
    capacity and backpressure behavior explicitly.
-   Never silently drop order, fill, order-book, or other
    correctness-critical events.
-   Observe and handle task failures. Do not launch untracked
    fire-and-forget tasks.
-   Avoid holding locks across `await`.
-   Do not assume callback arrival order is equivalent to exchange event
    order.

## Diagnostics and analyzers

Use the repository's configured analyzers and formatting rules. Prefer
fixing warnings at source. Add a suppression only with a narrow scope
and a comment explaining why it is safe.

## Performance workflow

1.  Establish a representative workload.
2.  Measure baseline throughput, latency, allocations, and queue depth.
3.  Identify the actual bottleneck.
4.  Make one targeted optimization.
5.  Re-run correctness tests and benchmarks.
6.  Keep the optimization only if measurements show a meaningful
    improvement without weakening correctness.

## Before completing

-   Build affected projects.
-   Run relevant unit/integration tests.
-   Review nullable/analyzer warnings.
-   Check cancellation, disposal, exception paths, and logging.
-   Summarize assumptions and any untested behavior.
