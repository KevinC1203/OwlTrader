# QuantTrading Event Specification

**Status:** Approved v1.0\
**Approved:** 2026-12-12 (Asia/Taipei)\
**Purpose:** Define event ordering, command processing, event envelopes,
state transitions, and replay requirements.

## 1. Event model

QuantTrading is event-driven. Commands express intent; events record
accepted facts or observed external outcomes.

-   **Command:** request to perform an action, e.g. SubmitOrder.
-   **Event:** fact that has occurred, e.g. OrderAccepted or
    FillReceived.
-   **Query:** read-only request for current state.

Commands may be rejected. Events are immutable once accepted into the
event stream.

## 2. Event envelope

Every core-dispatched event should include:

  Field                Meaning
  -------------------- --------------------------------------------------------
  EventId              Unique identity for deduplication and diagnostics
  SequenceNumber       Monotonic core processing sequence
  EventTimestampNs     Source/business event time in UTC nanoseconds
  ReceiveTimestampNs   Local receive time
  CorrelationId        Connects related commands/events
  CausationId          Identifies the command or event that caused this event
  Source               Provider, broker, backtest, or internal component
  SchemaVersion        Serialized schema version

Source sequence numbers are retained separately from core sequence
numbers.

Sequence numbers must be monotonic within the event stream. If multiple
ingress queues are used, a single core sequencer assigns the definitive
processing order.

## 3. Processing model

1.  Background I/O receives external data.
2.  Adapter validates and normalizes the message.
3.  Adapter posts a typed message to the core ingress.
4.  Core sequencer assigns sequence number.
5.  Core event loop dispatches the message.
6.  Domain state is updated by the owning component.
7.  Resulting domain events are published in a defined order.
8.  Persistence/logging workers receive immutable copies or serialized
    records asynchronously.

A handler must not mutate authoritative state from a background thread.

### 3.1 Core ingress message types (MVP)

| Ingress type | Handler responsibility |
| --- | --- |
| `SubmitOrderCommand` / `CancelOrderCommand` | `ExecutionEngine` |
| `MarketDataEvent` (`Quote` / `Trade` / `Bar`) | `DataEngine`; non-trial `Trade` → `OnTrade` when subscribed; `Bar` cache only |
| `AdvanceCoreTimeCommand` | `BacktestClock.AdvanceTo` when applicable |
| `BacktestMatchTradeIngress` | Backtest venue match after `OnTrade` → fill ingress posts |
| `BrokerOrderAcceptedIngress` etc. | `ExecutionEngine.Apply*` |
| Outbound | `IOutboundExecutionSink` → `ExecutionIoWorker` → broker adapter → ingress |

## 4. Ordering guarantees

-   Events accepted by the core are processed in sequence-number order.
-   For a single source stream, source order must be preserved unless
    the adapter explicitly documents a reorder buffer.
-   A detected source sequence gap is surfaced as a system event.
-   Order and fill events must not be silently dropped.
-   Events with identical timestamps are ordered by core sequence, not
    by timestamp alone.
-   Event time and receive time are distinct; do not reorder live
    order/fill events solely by event timestamp.

## 5. Command processing

Commands are dispatched on the core thread. A command handler validates
the command, checks preconditions, and either emits a rejection
result/event or initiates an asynchronous external operation.

For external operations:

-   The core creates a local intent and correlation ID.
-   An I/O worker sends the request.
-   The worker posts the response or error back to the core.
-   The core applies the response through the state machine.
-   A timeout creates an uncertain outcome where appropriate; it does
    not prove the broker failed to receive the request.

## 6. Order event lifecycle

Minimum lifecycle events:

-   OrderInitialized
-   OrderSubmitted
-   OrderAccepted
-   OrderRejected
-   OrderPartiallyFilled
-   OrderFilled
-   OrderCancelRequested
-   OrderCanceled
-   OrderCancelRejected
-   OrderUpdateRequested
-   OrderUpdated
-   OrderUpdateRejected
-   OrderStatusUnknown
-   OrderReconciled

**Broker-primary status rule.** State changes must reflect broker API
outcomes where applicable (REQ-002 §3.0). Adapters post ingress events
only after mapping vendor status or messages per integration docs.
`OrderRejected` follows documented broker rejection signals, not local
inference. Unmapped or missing broker responses yield
`OrderStatusUnknown` and reconciliation.

Possible transitions:

  --------------------------------------------------------------------------
  Current state           Incoming event          Next state
  ----------------------- ----------------------- --------------------------
  Initialized             Submitted               Submitted

  Submitted               Accepted                Accepted

  Submitted               Rejected                Rejected

  Submitted               Timeout/uncertain       Unknown
                          response                

  Accepted                Partial fill            PartiallyFilled

  Accepted                Full fill               Filled

  Accepted                Cancel requested        PendingCancel

  PartiallyFilled         Additional partial fill PartiallyFilled

  PartiallyFilled         Remaining quantity      Filled
                          filled                  

  PartiallyFilled         Cancel requested        PendingCancel

  PendingCancel           Cancel confirmed        Canceled

  PendingCancel           Fill arrives            PartiallyFilled or Filled

  PendingCancel           Cancel rejected         CancelRejected or prior
                                                  working state, per broker
                                                  semantics

  Unknown                 Reconciliation says     Accepted/PartiallyFilled
                          working                 

  Unknown                 Reconciliation says     Filled
                          filled                  

  Unknown                 Reconciliation says     Canceled
                          canceled                

  Unknown                 Reconciliation says     Rejected
                          rejected                
  --------------------------------------------------------------------------

The exact post-`CancelRejected` state must preserve broker working
status and be represented explicitly if required by the broker mapping.
Do not assume a cancel rejection means the order is accepted unchanged
without verifying current broker state via broker query or documented
callback semantics.

## 7. Fill processing and idempotency

A fill must be applied exactly once.

-   Prefer broker execution ID as the deduplication key.
-   Store the deduplication key durably when live persistence is
    enabled.
-   Reject or quarantine duplicate execution reports.
-   A fill correction or bust is a separate event with a reference to
    the original fill.
-   Validate that cumulative filled quantity does not exceed original
    quantity unless the venue's documented semantics require special
    handling.
-   Update order state, position, PnL, fees, and risk exposure in a
    consistent transaction-like core dispatch.

## 8. Cancel and modify races

The following are expected, not exceptional edge cases:

-   A fill arrives after a cancel request but before cancel
    confirmation.
-   A cancel confirmation arrives after a partial fill.
-   A modify request races with a fill.
-   A broker reports cancel rejection because the order is already
    filled.
-   Network timeout occurs after the broker accepted the request.

The engine must process the actual broker events in received order and
reconcile final state. It must not infer a cancel or modify result from
the request alone.

## 9. Market data events

Event types:

-   QuoteReceived
-   TradeReceived
-   BarUpdated
-   BarClosed
-   OrderBookSnapshotReceived
-   OrderBookDeltaReceived
-   DataGapDetected
-   DataSubscriptionChanged
-   MarketDataConnectionChanged

For order-book data, a gap invalidates the local book until a valid
snapshot and subsequent contiguous deltas are received.

Bar aggregation rules must define:

-   Time zone and session calendar.
-   Start- or end-stamped convention.
-   Boundary inclusion.
-   Handling of no-trade intervals.
-   Late/out-of-order tick policy.
-   Whether a bar can be revised after close.

Backtest and live aggregation must share the same implementation and
configuration.

### 9.1 Per-tick core ordering (backtest and live)

For each non-trial trade tick with index `T` on the core thread:

1. `AdvanceCoreTimeCommand` to tick exchange time.
2. `DataEngine.Process(TradeReceived)` (cache, internal 1m bar roll-up).
3. `IStrategy.OnTrade` when `MarketDataType.Trade` is subscribed.
4. Backtest only: `BacktestMatchTradeIngress` for working orders with
   `SubmittedTradeIndex < T`.

Simulated accepts from step 3 set `SubmittedTradeIndex = T` and must not
fill on tick `T`.

## 10. Event journal and replay

The event journal should record enough information to reproduce a run:

-   Ordered input events.
-   Commands that affect trading decisions.
-   Configuration snapshot.
-   Strategy identifier/version and parameters.
-   Instrument metadata version.
-   Data manifest.
-   Fee/slippage/fill model configuration.
-   Random seed if applicable.
-   Software build/version.

Replay modes:

1.  **Market-data replay:** replays historical market data into strategy
    and simulated execution.
2.  **Event replay:** replays recorded normalized events to reproduce
    state.
3.  **Diagnostic replay:** replays a bounded sequence around a fault or
    order lifecycle.

A replay must not accidentally call a live broker adapter. Live and
replay composition roots must be separate.

## 11. Persistence and crash recovery

For live mode, define durability requirements before production use.

At minimum, persist:

-   Outbound order intent before or with the external send boundary.
-   Broker order identifiers and correlation IDs.
-   Accepted order/fill/cancel/reject events.
-   Fill deduplication keys.
-   Account and position reconciliation snapshots.
-   Critical risk state changes.

After restart:

1.  Load last durable state and event position.
2.  Connect to broker in non-trading mode.
3.  Query open orders, positions, and account.
4.  Reconcile local and broker state.
5.  Identify unknown or orphaned orders.
6.  Enable trading only after reconciliation passes.

The persistence design must explicitly state whether it is
write-through, buffered, or best-effort. A buffered journal has a
measurable potential data-loss window and must not be presented as
durable without qualification.

## 12. Failure and backpressure policy

-   Critical order/fill queue overflow: fault or safe mode; never silent
    drop.
-   Market-data queue overflow: raise data-quality alarm; invalidate
    affected stream if continuity is compromised.
-   Persistence failure: disable live order entry or enter configured
    safe mode.
-   Logging failure: preserve critical safety events through a separate
    path.
-   UI consumer lag: throttle UI projection, not core event processing.
-   Adapter disconnect: stop new orders according to policy and initiate
    recovery/reconciliation.

## 13. Deterministic replay acceptance

Given the same ordered input events, initial state, configuration,
strategy build, and random seed:

-   Final order states must match.
-   Fill sequence and quantities must match.
-   Position and PnL results must match.
-   Risk decisions must match.
-   Event sequence and causation relationships must match, excluding
    explicitly nondeterministic diagnostic metadata.
