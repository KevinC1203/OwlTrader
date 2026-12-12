---
description: Build deterministic, realistic QuantTrading backtests with
  correct time semantics, fills, fees, slippage, futures rollover, and
  protection against look-ahead bias.
name: quantitative-backtesting
---

# QuantTrading Quantitative Backtesting Skill

## Mission

Make backtest results reproducible and honest. A backtest must model
what the strategy could have known and what orders could realistically
have executed.

## Required context

Read: - `docs/ARCHITECTURE.md` - `docs/DOMAIN_MODEL.md` -
`docs/INTERFACES.md` - `docs/EVENT_SPECIFICATION.md` -
`docs/TEST_PLAN.md` Inspect data schema, timestamp conventions, fill
simulator, and instrument definitions.

## MVP baseline

Unless the user explicitly changes scope, respect the documented MVP: -
C# engine first; Python strategy runtime is deferred. - Taiwan futures,
initially TX as specified in project docs. - 1-minute bars and
CSV/Parquet historical input. - EMA example strategy. - Simulated market
and limit orders. - Fees, slippage, PnL, equity curve, and drawdown. -
Continuous futures roll according to configured trading days before
expiry. - No back-adjustment for the documented initial rollover
policy. - Continuous synthetic instruments are for research/data
continuity only; orders must map to actual tradable expiry contracts.

## No-look-ahead rules

1.  A strategy may only access information available at its decision
    timestamp.
2.  Do not use a bar's final high/low/close to make a decision that is
    assumed to occur before that bar closes.
3.  Define whether a signal is evaluated at bar open, intrabar, or bar
    close.
4.  Define when an order becomes eligible for execution relative to
    signal generation.
5.  Avoid forward-filled future values, centered rolling windows, and
    incorrectly aligned indicators.
6.  Compute indicators using only current and prior observations.
7.  Keep training/optimization periods separate from evaluation periods
    where relevant.
8.  Document survivorship, selection, and data-quality limitations.

## Fill simulation

-   State the assumptions for market, limit, stop, and other supported
    order types.
-   A touched limit price is not automatically a guaranteed fill unless
    the model explicitly assumes it.
-   Model latency/activation timing consistently; do not fill an order
    using market data that occurred before the order was active.
-   Apply slippage and fees at clearly defined points.
-   Handle partial fills only if the fill model supports them; otherwise
    state the simplifying assumption.
-   Avoid optimistic fills from bar-only data when intrabar ordering is
    unknown.
-   Make fill-model assumptions configurable and visible in reports.

## Futures and rollover

-   Use the configured exchange calendar and trading-day convention; do
    not substitute calendar-day arithmetic.
-   Resolve the active contract using the documented roll rule and
    historical contract metadata.
-   Do not submit orders to the synthetic continuous symbol.
-   Preserve the actual contract identity for fills, positions, margin,
    and realized PnL.
-   Keep roll decisions reproducible and test boundary dates, holidays,
    missing sessions, and expiry.
-   Do not back-adjust prices when the project baseline specifies no
    adjustment.
-   Validate that strategy indicators behave as intended across contract
    changes.

## Metrics and validation

Report, where supported: - Net and gross PnL. - Fees and slippage. -
Equity curve and drawdown. - Trade count, win rate, average win/loss,
and exposure. - Position and contract-level attribution. - Data range,
strategy parameters, fill assumptions, and roll configuration.

Add tests for: - Indicator values against hand-calculated fixtures. -
Bar timestamp alignment and session boundaries. -
Signal-to-order-to-fill timing. - Fees/slippage arithmetic. - Rollover
dates and actual-contract mapping. - Repeat-run determinism. - Edge
cases: missing bars, duplicate bars, daylight/session transitions, and
partial data.

## Avoid

-   Optimizing parameters on the final evaluation period and reporting
    it as out-of-sample.
-   Filling at a price that was not available after order activation.
-   Ignoring commissions, exchange fees, or slippage.
-   Mixing continuous-symbol prices with actual-contract execution
    accounting.
-   Claiming a strategy is profitable based on a single backtest without
    robustness checks.
