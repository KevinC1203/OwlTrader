namespace QuantTrading.Domain;

/// <summary>Advance deterministic clocks on the Trading Core thread.</summary>
public sealed record AdvanceCoreTimeCommand
{
    public required long UtcNanoseconds { get; init; }
}

/// <summary>Trading calendar session boundary: expire ROD orders on the core thread.</summary>
public sealed record TradingSessionEndedCommand
{
    public required long EventTimestampNs { get; init; }
}

/// <summary>Backtest-only: simulate venue matching after OnTrade for one tick.</summary>
public sealed record BacktestMatchTradeIngress
{
    public required int TradeIndex { get; init; }

    public required TradeTick Trade { get; init; }

    public string? FillModelConfiguration { get; init; }
}

public interface IExecutionIngressEvent;

public sealed record BrokerOrderAcceptedIngress(OrderId OrderId) : IExecutionIngressEvent;

public sealed record BrokerOrderRejectedIngress(OrderId OrderId, string? Reason = null) : IExecutionIngressEvent;

public sealed record BrokerCancelSucceededIngress(OrderId OrderId) : IExecutionIngressEvent;

public sealed record BrokerCancelFailedIngress(OrderId OrderId) : IExecutionIngressEvent;

public sealed record BrokerModifySucceededIngress(
    OrderId OrderId,
    OrderModification AppliedModification) : IExecutionIngressEvent;

public sealed record BrokerModifyFailedIngress(OrderId OrderId, string? Reason = null) : IExecutionIngressEvent;

public sealed record BrokerFillReceivedIngress(Fill Fill, string DeduplicationKey) : IExecutionIngressEvent;

/// <summary>Broker timeout, status 9, unmapped status, or ambiguous cancel (REQ-002 §3.0, §5).</summary>
public sealed record BrokerOrderUnknownIngress(OrderId OrderId, string? Reason = null) : IExecutionIngressEvent;

/// <summary>IOC/FOK remainder or status 40 — remainder canceled without full fill trail yet (REQ-002 §4.2).</summary>
public sealed record BrokerRemainderCanceledIngress(OrderId OrderId) : IExecutionIngressEvent;

/// <summary>Event 300 — mark all broker-submitted working orders Unknown; halt new orders until reconcile.</summary>
public sealed record BrokerConnectionLostIngress(string? Reason = null) : IExecutionIngressEvent;

/// <summary>Reconciliation could not resolve an Unknown order after bounded retries (REQ-002 §5).</summary>
public sealed record OrderReconciliationEscalatedIngress(OrderId OrderId, string Reason) : IExecutionIngressEvent;

/// <summary>Apply a broker query snapshot to an Unknown order (fills posted separately).</summary>
public sealed record BrokerOrderReconciledIngress(
    OrderId OrderId,
    OrderReconciliationTarget Target) : IExecutionIngressEvent;

/// <summary>Background reconciliation outcome (fills applied separately when delta &gt; 0).</summary>
public sealed record BrokerOrderReconciliationResultIngress(
    OrderId OrderId,
    OrderReconciliationTarget? Target,
    decimal FillQuantityDelta,
    bool Escalated,
    string? Reason) : IExecutionIngressEvent;

/// <summary>Local vs broker position net mismatch after startup/reconnect reconcile (REQ-003 §2).</summary>
public sealed record PositionReconciliationFailedIngress(string Reason) : IExecutionIngressEvent;