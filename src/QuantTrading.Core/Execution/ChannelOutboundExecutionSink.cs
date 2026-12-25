namespace QuantTrading.Core.Execution;

using System.Threading.Channels;
using QuantTrading.Abstractions;
using QuantTrading.Domain;

internal sealed class ChannelOutboundExecutionSink : IOutboundExecutionSink
{
    private readonly ChannelWriter<OutboundExecutionIntent> _writer;

    public ChannelOutboundExecutionSink(ChannelWriter<OutboundExecutionIntent> writer) =>
        _writer = writer;

    public void EnqueueSubmit(Order order) =>
        _writer.TryWrite(new OutboundSubmitIntent(order));

    public void EnqueueCancel(OrderId orderId, BrokerClientId executionClientId) =>
        _writer.TryWrite(new OutboundCancelIntent(orderId, executionClientId));

    public void EnqueueModify(OrderId orderId, BrokerClientId executionClientId, OrderModification modification) =>
        _writer.TryWrite(new OutboundModifyIntent(orderId, executionClientId, modification));
}