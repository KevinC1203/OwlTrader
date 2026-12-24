namespace QuantTrading.Abstractions;

public sealed record BrokerTradingSyncResult(bool Success, string? Warning = null);