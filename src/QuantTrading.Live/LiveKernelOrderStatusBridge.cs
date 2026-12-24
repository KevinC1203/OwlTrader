namespace QuantTrading.Live;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

/// <summary>Deferred lookup of core order status for Fubon ingress mapping.</summary>
public sealed class LiveKernelOrderStatusBridge
{
    private IExecutionEngine? _execution;

    public void Bind(ITradingKernel kernel) => _execution = kernel.Execution;

    public OrderStatus? TryGetStatus(OrderId orderId) => _execution?.GetOrder(orderId)?.Status;
}