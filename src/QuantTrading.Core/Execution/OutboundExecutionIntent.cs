namespace QuantTrading.Core.Execution;

using QuantTrading.Domain;

internal abstract record OutboundExecutionIntent;

internal sealed record OutboundSubmitIntent(Order Order) : OutboundExecutionIntent;

internal sealed record OutboundCancelIntent(OrderId OrderId, BrokerClientId ExecutionClientId) : OutboundExecutionIntent;

internal sealed record OutboundModifyIntent(
    OrderId OrderId,
    BrokerClientId ExecutionClientId,
    OrderModification Modification) : OutboundExecutionIntent;