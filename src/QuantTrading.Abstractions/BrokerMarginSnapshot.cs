namespace QuantTrading.Abstractions;

/// <summary>Broker-reported margin snapshot for live account display (adapter-sourced).</summary>
public sealed record BrokerMarginSnapshot(decimal Equity, decimal MarginRequirement);