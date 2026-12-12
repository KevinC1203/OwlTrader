# QuantTrading Interface Specification

**Status:** Draft v1.0\
**Purpose:** Define stable contracts between domain, core engines,
strategies, adapters, and application services.

## 1. Contract conventions

-   Interfaces are defined in `QuantTrading.Abstractions` unless they
    are internal implementation contracts.
-   Domain types live in `QuantTrading.Domain`.
-   Async methods are used at I/O boundaries.
-   Core-owned state mutation is synchronous and serialized on the
    Trading Core thread.
-   CancellationToken is required for potentially long-running I/O.
-   Avoid exposing mutable collections; return immutable snapshots or
    read-only views.
-   Public interfaces should be small and purpose-specific.
-   Breaking interface changes require an architecture decision record
    and contract-test updates.

## 2. Clock

``` csharp
public interface IClock
{
    long UtcNowNs { get; }
    DateTimeOffset UtcNow { get; }

    Guid Schedule(long timestampNs, Action callback);
    bool Cancel(Guid timerId);
}
```

Implementations:

-   `LiveClock`: wall-clock driven.
-   `BacktestClock`: deterministic event-time driven.

Strategy code must use `IStrategyContext.Clock`, not direct wall-clock
APIs, for trading decisions.

## 3. Message bus and event loop

``` csharp
public interface IMessageBus
{
    void Publish<T>(T message) where T : notnull;
    IDisposable Subscribe<T>(Action<T> handler) where T : notnull;
    void Send<T>(T command) where T : notnull;
}

public interface ICoreEventLoop
{
    bool IsCoreThread { get; }
    long LastProcessedSequence { get; }

    void Post<T>(T message) where T : notnull;
    Task StartAsync(CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);
}
```

Rules:

-   `Post` is the thread-safe ingress operation.
-   `Publish` and `Send` are dispatched on the core thread unless
    explicitly documented otherwise.
-   Event handlers must not block.
-   Handler exceptions are caught at the dispatch boundary, logged with
    event identity, and routed through a defined fault policy.
-   Re-entrant synchronous dispatch must be prohibited or tightly
    controlled to avoid unbounded recursion.

## 4. Market data ports

``` csharp
public interface IDataClient
{
    Task ConnectAsync(CancellationToken cancellationToken);
    Task DisconnectAsync(CancellationToken cancellationToken);

    Task SubscribeAsync(
        InstrumentId instrumentId,
        MarketDataType dataType,
        CancellationToken cancellationToken);

    Task UnsubscribeAsync(
        InstrumentId instrumentId,
        MarketDataType dataType,
        CancellationToken cancellationToken);
}

public interface IDataEngine
{
    void Subscribe(InstrumentId instrumentId, MarketDataType dataType);
    void Unsubscribe(InstrumentId instrumentId, MarketDataType dataType);
    void Process(MarketDataEvent marketDataEvent);
}
```

Adapter requirements:

-   Convert provider messages into normalized domain events.
-   Preserve source event time, receive time, and source sequence where
    available.
-   Detect malformed messages and sequence gaps.
-   Never update engine caches directly from an I/O callback.
-   Expose connection and subscription status as system events.

## 5. Execution ports

``` csharp
public interface IExecutionClient
{
    Task ConnectAsync(CancellationToken cancellationToken);
    Task DisconnectAsync(CancellationToken cancellationToken);

    Task SubmitOrderAsync(
        Order order,
        CancellationToken cancellationToken);

    Task CancelOrderAsync(
        OrderId orderId,
        CancellationToken cancellationToken);

    Task ModifyOrderAsync(
        OrderId orderId,
        OrderModification modification,
        CancellationToken cancellationToken);

    Task QueryOpenOrdersAsync(CancellationToken cancellationToken);
    Task QueryPositionsAsync(CancellationToken cancellationToken);
    Task QueryAccountAsync(CancellationToken cancellationToken);
}

public interface IExecutionEngine
{
    void SubmitOrder(SubmitOrderCommand command);
    void CancelOrder(CancelOrderCommand command);
    void ModifyOrder(ModifyOrderCommand command);

    Order? GetOrder(OrderId orderId);
    IReadOnlyList<Order> GetOpenOrders();
}
```

The Execution Engine validates command shape, invokes Risk Engine,
creates local order state, and dispatches the external request through a
background adapter worker. Adapter responses are posted back to the core
as normalized execution events.

A network timeout after submission must result in an uncertain/unknown
state and reconciliation. It must not trigger blind resubmission.

### 5.1 Broker adapters and reconciliation

Adapter contracts and capabilities are specified in
[REQ-011](requirements/REQ-011-broker-adapters.md). Vendor API mapping
lives in `docs/integrations/*`.

-   Inbound: adapters post `IExecutionIngressEvent` and normalized
    `MarketDataEvent` instances only.
-   Outbound: `ExecutionIoWorker` invokes `IExecutionClient`; responses
    return via ingress.
-   Reconciliation: after disconnect, timeout, or `Unknown`, query open
    orders and fills within the bounded window defined in
    `docs/config/templates/execution-reconciliation.json` before
    resuming new orders (REQ-002 §4).
-   Live production requires `integration.<vendor>.verified=true` after
    integration VALIDATION checklists pass.

## 6. Risk

``` csharp
public interface IRiskEngine
{
    RiskCheckResult ValidateOrder(OrderRequest request);

    void OnOrderEvent(OrderEvent orderEvent);
    void OnPositionEvent(PositionEvent positionEvent);
    void OnAccountUpdate(AccountSnapshot account);

    void EnableTrading();
    void DisableTrading(string reason);
}
```

`RiskCheckResult` contains:

-   IsAccepted
-   RejectionCode
-   Human-readable reason
-   Relevant limit identifier
-   Validation timestamp

MVP checks:

-   Maximum order quantity.
-   Maximum net or gross position (policy-defined).
-   Available margin / buying power.
-   Instrument tradability and session.
-   Price/tick validity.
-   Trading enabled state.
-   Rate limits.

Risk decisions must be logged and testable. A strategy cannot bypass the
risk boundary.

## 7. Portfolio views

``` csharp
public interface IPortfolioView
{
    AccountSnapshot? GetAccount(AccountId accountId);
    Position? GetPosition(AccountId accountId, InstrumentId instrumentId);
    IReadOnlyList<Position> GetPositions(AccountId accountId);
    decimal GetRealizedPnL(AccountId accountId);
    decimal GetUnrealizedPnL(AccountId accountId);
    decimal GetEquity(AccountId accountId);
}
```

The portfolio engine processes accepted fills and broker account
updates. It must distinguish broker-reported account values from
internally calculated estimates.

## 8. Market-data and cache views

``` csharp
public interface IMarketDataView
{
    QuoteTick? GetLastQuote(InstrumentId instrumentId);
    TradeTick? GetLastTrade(InstrumentId instrumentId);
    Bar? GetLastBar(InstrumentId instrumentId, BarType barType);
}
```

Views are read-only. Strategies cannot mutate cache objects or obtain
internal mutable collections.

## 9. Strategy contracts

``` csharp
public interface IStrategy
{
    string StrategyId { get; }

    void OnStart(IStrategyContext context);
    void OnQuote(QuoteTick quote);
    void OnTrade(TradeTick trade);
    void OnBar(Bar bar);
    void OnOrderEvent(OrderEvent orderEvent);
    void OnStop();
}

public interface IStrategyContext
{
    IClock Clock { get; }
    IMarketDataView MarketData { get; }
    IPortfolioView Portfolio { get; }

    void Subscribe(InstrumentId instrumentId, MarketDataType dataType);
    void SubmitOrder(OrderRequest request);
    void CancelOrder(OrderId orderId);
    void Log(StrategyLogLevel level, string message);
}
```

Rules:

-   Strategy callbacks execute on the core thread in MVP.
-   Callbacks must be short and non-blocking.
-   Strategies cannot access `IExecutionClient`, broker SDKs, or mutable
    caches.
-   Strategy exceptions disable or quarantine the affected strategy
    according to a configured policy; they must not crash the process
    silently.
-   Strategy parameters are immutable snapshots during a run unless
    dynamic parameter changes are explicitly supported.

## 10. Data catalog

``` csharp
public interface IDataCatalog
{
    Task<IReadOnlyList<Instrument>> GetInstrumentsAsync(
        InstrumentQuery query,
        CancellationToken cancellationToken);

    Task ImportBarsAsync(
        BarImportRequest request,
        CancellationToken cancellationToken);

    IAsyncEnumerable<Bar> ReadBarsAsync(
        BarQuery query,
        CancellationToken cancellationToken);
}
```

The catalog must validate schema, instrument identity, timestamp
convention, duplicates, ordering, and gaps. Import reports must identify
rejected rows and reasons.

## 11. Backtest

``` csharp
public interface IBacktestEngine
{
    Task<BacktestResult> RunAsync(
        BacktestRequest request,
        IProgress<BacktestProgress>? progress,
        CancellationToken cancellationToken);

    void RequestStop();
}
```

`BacktestRequest` includes:

-   Strategy identifier and parameter snapshot.
-   Instruments and bar types.
-   Start/end time.
-   Initial capital and account currency.
-   Fee model configuration.
-   Slippage model configuration.
-   Fill model configuration.
-   Rollover policy and contract mapping version.
-   Random seed if any model is stochastic.
-   Data manifest/version.

`BacktestResult` includes trades, orders, fills, equity curve, PnL,
fees, drawdown, exposure, run metadata, warnings, and reproducibility
manifest.

## 12. Application services

Desktop should use application-level use cases, not internal engine
classes directly.

Example service contracts:

``` csharp
public interface IBacktestApplicationService
{
    Task<BacktestResult> RunAsync(
        BacktestRequest request,
        IProgress<BacktestProgress>? progress,
        CancellationToken cancellationToken);
}

public interface ITradingApplicationService
{
    Task StartSimulationAsync(CancellationToken cancellationToken);
    Task StartLiveAsync(CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);
    Task SubmitManualOrderAsync(
        OrderRequest request,
        CancellationToken cancellationToken);
}
```

Manual orders must pass through the same risk and execution path as
strategy orders.

## 13. Adapter contract requirements

Each broker adapter must document:

-   Authentication/session lifecycle.
-   Callback thread guarantees.
-   Order type and time-in-force mapping.
-   Price/quantity constraints.
-   Broker order ID mapping.
-   Execution ID availability and deduplication.
-   Cancel/modify semantics.
-   Error codes and retryability.
-   Rate limits.
-   Reconnect and state-query behavior.
-   Account/position snapshot semantics.
-   Market session and holiday behavior.

Do not encode broker-specific enum values in Domain.

## 14. Python extension point (later phase)

Python is not part of MVP. The later Python bridge must implement the
same strategy lifecycle and context semantics as `IStrategy`.

Requirements for the later adapter:

-   Explicit Python environment and version management.
-   Defined GIL ownership and callback policy.
-   Strict callback duration and exception handling.
-   No direct access to engine internals.
-   Versioned DTO boundary for Python-visible types.
-   Benchmarks for conversion overhead and callback latency.
-   C# strategy remains available for latency-sensitive use cases.

Do not add Python.NET references to the MVP core projects.

## 15. Contract versioning

-   Public contracts are versioned with the application.
-   Breaking changes require a migration note and tests.
-   Serialized event and data schemas have independent schema versions.
-   Adapter compatibility is verified with contract tests.
