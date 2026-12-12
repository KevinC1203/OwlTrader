---
description: Implement and review order submission, order state
  transitions, partial fills, cancel/replace races, deduplication,
  timeout recovery, and broker adapter behavior.
name: trading-execution
---

# QuantTrading Trading Execution Skill

## Mission

Protect order lifecycle correctness under asynchronous, duplicated,
delayed, missing, and out-of-order broker/exchange events.

## Required context

Read: - `docs/DOMAIN_MODEL.md` - `docs/INTERFACES.md` -
`docs/EVENT_SPECIFICATION.md` - `docs/TEST_PLAN.md` Inspect the existing
order aggregate/state machine and adapter contracts before changing
behavior.

## Non-negotiable rules

1.  The order state machine in `docs/DOMAIN_MODEL.md` is the baseline.
    Do not invent shortcuts or skip states without an explicit
    specification change.
2.  Distinguish local intent, broker acknowledgement, exchange
    acceptance, execution, and final cancellation/rejection where the
    adapter exposes those concepts.
3.  A successful API call/HTTP response does not necessarily mean an
    order is accepted by the exchange.
4.  A timeout does not prove that an order was not submitted. Treat
    ambiguous outcomes as unknown and reconcile before retrying.
5.  A cancel request does not guarantee cancellation. Fills may arrive
    while cancellation is pending.
6.  Partial fills are first-class events. Update cumulative filled
    quantity, leaves quantity, average fill price, fees, and position
    effects consistently.
7.  Deduplicate fills using stable execution identifiers and a
    documented fallback policy when the broker does not provide one.
8.  Do not infer a fill from an order status alone unless the broker
    contract explicitly defines that meaning.
9.  Preserve raw broker identifiers and normalized internal identifiers
    for audit and reconciliation.
10. Risk checks must run at the specified point before an order is sent.
    Re-check any state that may have changed before dispatch if the
    architecture requires it.

## State transition discipline

For every state transition: - Define the triggering event. - Define
allowed source states. - Define the resulting state. - Define quantity
and average-price effects. - Define whether the transition is terminal
or recoverable. - Define emitted events and persistence/audit
requirements. - Define behavior for duplicates and invalid transitions.

Never overwrite a terminal state merely because a late event arrived.
Instead, apply the documented reconciliation policy and retain the event
for audit.

## Cancel and replace races

Explicitly handle: - Fill before cancel acknowledgement. - Partial fill
followed by cancel acknowledgement. - Full fill racing with cancel
acknowledgement. - Cancel rejection. - Duplicate cancel
acknowledgement. - Late fill after local cancellation. - Replace/update
request racing with fill or cancel. - Broker timeout with unknown final
state.

Do not assume the order's remaining quantity is zero until confirmed by
fills or a terminal broker event with reliable semantics.

## Adapter boundary

-   Keep vendor SDK objects and enums inside `Adapters.*`.
-   Normalize broker messages into domain/application messages.
-   Map internal order types, time-in-force, side, position effect, and
    status explicitly.
-   Reject unsupported combinations clearly; never silently map to a
    different order instruction.
-   Preserve broker error code/message and classify retryability without
    discarding original details.
-   Make idempotency and client-order-ID behavior explicit.

## Required tests

At minimum, test: - Submit accepted, rejected, and timed out. - Full
fill and multiple partial fills. - Duplicate fill and duplicate
status. - Cancel success and cancel rejection. - Fill/cancel race in
both event orders. - Replace/fill race. - Late or out-of-order events. -
Restart/reconciliation of an order with unknown state. - Quantity,
average price, fee, position, and PnL consistency.

Use table-driven tests for transition matrices where practical. Include
property/invariant tests for nonnegative leaves quantity and cumulative
fill not exceeding accepted quantity unless the domain explicitly models
overfill/correction.

## Avoid

-   Treating cancel request as cancel confirmation.
-   Retrying an ambiguous submit blindly.
-   Counting duplicate executions twice.
-   Using floating-point arithmetic for financial values.
-   Hiding invalid transitions with broad exception handling.
