# QuantTrading Domain Model Specification

**Status:** Approved v1.0\
**Approved:** 2026-12-12 (Asia/Taipei)\
**Purpose:** Define broker-neutral domain concepts shared by all engines
and adapters.

## 1. Domain rules

-   Domain types contain business meaning, not UI or vendor-specific
    details.
-   Use immutable value objects where practical.
-   Use explicit identifiers; do not use display symbols as globally
    unique IDs.
-   Use UTC nanoseconds for event timestamps and a separate exchange
    calendar/time-zone service for trading-session interpretation.
-   Preserve source timestamps and receive timestamps separately when
    both are available.
-   Use decimal or fixed-point representations for prices, quantities,
    and money; do not use binary floating point for financial
    accounting.
-   All event types carry an event ID and monotonic sequence number once
    accepted by the core.

## 2. Identifiers and value objects

Recommended first-pass C# types:

``` csharp
public readonly record struct InstrumentId(string Value);
public readonly record struct StrategyId(string Value);
public readonly record struct AccountId(string Value);
public readonly record struct VenueId(string Value);
public readonly record struct OrderId(string Value);
public readonly record struct ClientOrderId(string Value);
public readonly record struct FillId(string Value);
public readonly record struct EventId(Guid Value);

public readonly record struct Price(decimal Value);
public readonly record struct Quantity(decimal Value);
public readonly record struct Money(decimal Value);
public readonly record struct UtcNanoseconds(long Value);
```

Validation rules:

-   IDs cannot be null, empty, or whitespace.
-   Price and quantity validation is instrument-aware and occurs at
    command validation.
-   Money includes currency context where multi-currency accounting is
    supported.
-   Do not assume all instruments have integer quantities or identical
    tick sizes.

## 3. Instrument

`Instrument` describes a tradable contract.

Required fields:

-   `InstrumentId`
-   `Symbol`
-   `Exchange` or `VenueId`
-   `AssetClass`
-   `Currency`
-   `PricePrecision`
-   `QuantityPrecision`
-   `TickSize`
-   `ContractMultiplier`
-   `MinimumOrderQuantity`
-   `ExpiryDate` (nullable for non-expiring instruments)
-   `TradingCalendarId`
-   `IsTradable`

Optional/configurable fields:

-   Settlement type.
-   Margin schedule identifier.
-   Product family.
-   Underlying instrument.
-   Option strike and call/put attributes.
-   Contract-specific fee schedule identifier.

The instrument master must distinguish individual expiry contracts from
continuous synthetic instruments.

## 4. Market data

### 4.1 QuoteTick

Fields:

-   InstrumentId
-   BidPrice
-   AskPrice
-   BidSize
-   AskSize
-   EventTimestamp
-   ReceiveTimestamp
-   SourceSequence (nullable)
-   CoreSequence (assigned on core acceptance)

Validation:

-   Bid and ask must satisfy configured price rules.
-   Crossed or locked markets are not automatically discarded; validity
    policy is configurable and observable.
-   A source sequence gap in order-book data requires recovery.

### 4.2 TradeTick

Fields:

-   InstrumentId
-   Price
-   Quantity
-   AggressorSide (Unknown/Buy/Sell where supplied)
-   EventTimestamp
-   ReceiveTimestamp
-   SourceSequence (nullable)

### 4.3 OrderBookDelta and OrderBookSnapshot

If order-book support is enabled, define explicit snapshot and delta
types with side, price, size, action, level or order identifier as
appropriate to the source protocol. Never treat a delta stream as
independently valid after a detected sequence gap; request a new
snapshot.

### 4.4 Bar

Fields:

-   InstrumentId
-   BarType (e.g. 1-minute)
-   Open
-   High
-   Low
-   Close
-   Volume
-   StartTimestamp
-   EndTimestamp
-   IsClosed
-   Source (provider, aggregation, or catalog)

Specify whether bars are start-stamped or end-stamped. The convention
must be consistent across catalog, backtest, and live aggregation.
**MVP convention (REQ-001):** start-stamped, left-closed right-open
minute bars; `StartTimestamp` is the bar label. Closed bars are written
to `IMarketDataView` for risk, UI, and diagnostics; **strategies are
triggered by non-trial `TradeTick` (`OnTrade`)**, not by `OnBar`. Golden
fixtures use `StartStamped_LeftClosedRightOpen` (see REQ-010 manifest).

Bar invariants:

-   High \>= max(Open, Close, Low).
-   Low \<= min(Open, Close, High).
-   Volume \>= 0.
-   EndTimestamp \> StartTimestamp.
-   A strategy must not receive a bar as closed before its configured
    completion boundary.

## 5. Orders

### 5.1 OrderRequest

Strategy-facing intent:

-   InstrumentId
-   Side (Buy/Sell)
-   OrderType (Market/Limit; MVP)
-   Quantity
-   LimitPrice (required for Limit)
-   TimeInForce
-   StrategyId
-   AccountId (if applicable)
-   ClientOrderId / idempotency key
-   Optional tags

### 5.2 Order

Engine-owned order state:

-   OrderId
-   ClientOrderId
-   InstrumentId
-   Side
-   OrderType
-   OriginalQuantity
-   FilledQuantity
-   LeavesQuantity
-   LimitPrice
-   TimeInForce
-   Status
-   StrategyId
-   AccountId
-   CreatedTimestamp
-   UpdatedTimestamp
-   VenueOrderId (nullable)
-   RejectReason (nullable)

Do not let strategies mutate an Order object. State changes are applied
only by the OrderStateMachine in response to accepted commands and
execution events.

### 5.3 Order status

Minimum statuses:

-   Initialized
-   Submitted
-   Accepted
-   PartiallyFilled
-   Filled
-   PendingCancel
-   Canceled
-   Rejected
-   PendingUpdate
-   CancelRejected
-   UpdateRejected
-   Unknown

`Unknown` represents uncertainty, not a terminal failure. It requires
reconciliation before retry or replacement.

**Authoritative broker mapping.** Working and terminal order transitions
(except local `Denied` and calendar-driven `Expired`) must be justified by
broker API observations: callbacks, synchronous submit/cancel responses,
or reconciliation queries documented in `docs/integrations/`. Adapters map
vendor `status` and error text per integration tables; they must not emit
`Rejected` without a documented broker rejection signal. Unmapped status,
unlisted error messages, or absent outbound responses default to `Unknown`
and trigger reconciliation (REQ-002 §3.0).

## 6. Fills and executions

`Fill` fields:

-   FillId
-   OrderId
-   InstrumentId
-   Price
-   Quantity
-   Side
-   Commission
-   Currency
-   EventTimestamp
-   ReceiveTimestamp
-   VenueExecutionId (nullable)
-   LiquidityFlag (nullable)

Deduplication must use a stable execution identifier supplied by the
venue where available. If unavailable, adapter-specific deduplication
rules must be documented and tested.

A fill is immutable once accepted. Corrections or busts are represented
as separate correction events, not silent mutation.

## 7. Positions

Position fields:

-   PositionId
-   AccountId
-   InstrumentId
-   Side or signed quantity
-   Quantity
-   AverageEntryPrice
-   RealizedPnL
-   UnrealizedPnL
-   Fees
-   LastUpdatedTimestamp

The model must explicitly define whether long and short exposure are
represented as separate positions or netted. This is a
configuration/accounting policy, not an accidental implementation
detail.

For Taiwan futures, define close-today/close-yesterday behavior and
realized PnL conventions before production accounting. Do not assume
generic stock accounting applies.

## 8. Account and balances

Account snapshot fields:

-   AccountId
-   Currency
-   CashBalance
-   Equity
-   AvailableMargin
-   UsedMargin
-   MaintenanceMargin (where supplied)
-   BuyingPower (where meaningful)
-   SnapshotTimestamp

Account updates from a broker are authoritative external observations.
Internal estimates must be labeled separately from broker-reported
values.

## 9. Events

All core events should implement a common envelope:

``` csharp
public interface ITradingEvent
{
    EventId EventId { get; }
    long SequenceNumber { get; }
    long EventTimestampNs { get; }
    long ReceiveTimestampNs { get; }
}
```

SequenceNumber is assigned when the core accepts an event or command
into its ordered processing stream. Source sequence is retained
separately.

Event families:

-   MarketDataEvent: Quote, Trade, Bar, Book Snapshot/Delta.
-   OrderEvent: Submitted, Accepted, Rejected, PartiallyFilled, Filled,
    Cancelled, CancelRejected, Updated, UpdateRejected, Unknown.
-   PortfolioEvent: PositionOpened, PositionChanged, PositionClosed,
    AccountUpdated, PnLUpdated.
-   RiskEvent: OrderAcceptedByRisk, OrderRejectedByRisk,
    TradingDisabled, LimitBreached.
-   SystemEvent: ComponentStarted, ComponentStopped, ConnectionLost,
    ConnectionRestored, ReconciliationStarted, ReconciliationCompleted,
    DataGapDetected.

## 10. Continuous futures

A continuous futures instrument is synthetic and must not be directly
submitted to a broker.

Define:

-   ContinuousInstrumentId
-   Contract chain / eligible expiries
-   RolloverPolicy
-   Effective roll timestamp or trading date
-   Mapping from continuous instrument to actual contract
-   Price adjustment policy (MVP: none)
-   Calendar and holiday rules

For the initial Taiwan futures MVP:

-   Roll a configurable number of trading days before expiry.
-   Use the selected individual contract's raw prices without
    back-adjustment.
-   Keep the continuous series for research and signal generation.
-   Resolve each order to the currently active individual expiry
    contract at execution time.
-   Persist the mapping used for each backtest run so results can be
    reproduced.

Do not infer a rollover date using calendar days alone. Use an exchange
trading calendar and explicit expiry rules.

## 11. Instrument precision and financial arithmetic

-   Validate price against TickSize.
-   Validate quantity against MinimumOrderQuantity and
    QuantityPrecision.
-   Define rounding direction for order prices and computed values.
-   Keep raw execution price separate from display-formatted price.
-   Use decimal arithmetic for fees and PnL in MVP.
-   Add instrument-specific tests for multipliers, tick values,
    currency, and rounding.

## 12. Serialization and compatibility

-   Every persisted schema has a version.
-   Do not rely on default enum integer values in persisted data.
-   Prefer stable string or explicitly assigned numeric codes for
    serialized enums.
-   Include schema version and instrument metadata version in backtest
    manifests.
-   Schema migrations must be tested against representative prior files.

## 13. MVP domain subset

Implement first:

-   Instrument and InstrumentId.
-   QuoteTick, TradeTick, Bar.
-   OrderRequest, Order, OrderStatus.
-   Fill.
-   Position.
-   AccountSnapshot.
-   Event envelope and core event types.
-   Continuous-futures mapping metadata.

Defer advanced options analytics, full order-book modeling,
multi-currency portfolio consolidation, and complex corporate-action
models unless required by the first target instruments.
