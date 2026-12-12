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

/// <summary>Backtest-only: simulate venue matching for one bar before bar market event.</summary>
public sealed record BacktestMatchBarIngress
{
    public required int BarIndex { get; init; }

    public required Bar Bar { get; init; }

    public string? FillModelConfiguration { get; init; }
}

public interface IExecutionIngressEvent;

public sealed record BrokerOrderAcceptedIngress(OrderId OrderId) : IExecutionIngressEvent;

public sealed record BrokerOrderRejectedIngress(OrderId OrderId, string? Reason = null) : IExecutionIngressEvent;

public sealed record BrokerCancelSucceededIngress(OrderId OrderId) : IExecutionIngressEvent;

public sealed record BrokerCancelFailedIngress(OrderId OrderId) : IExecutionIngressEvent;

public sealed record BrokerFillReceivedIngress(Fill Fill, string DeduplicationKey) : IExecutionIngressEvent;