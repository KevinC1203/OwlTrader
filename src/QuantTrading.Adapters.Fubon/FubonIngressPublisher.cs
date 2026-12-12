namespace QuantTrading.Adapters.Fubon;

using QuantTrading.Domain;

/// <summary>Posts all ingress events produced by Fubon mappers (worker thread only).</summary>
public sealed class FubonIngressPublisher
{
    private readonly Action<IExecutionIngressEvent> _postIngress;

    public FubonIngressPublisher(Action<IExecutionIngressEvent> postIngress) =>
        _postIngress = postIngress;

    public IReadOnlyList<string> PublishStatus(
        int brokerStatus,
        OrderId orderId,
        OrderStatus coreStatus,
        decimal brokerFilledLot,
        string? errorMessage = null)
    {
        var mapping = FubonBrokerStatusMapper.Map(brokerStatus, orderId, coreStatus, brokerFilledLot, errorMessage);
        Publish(mapping);
        return mapping.Alerts;
    }

    public IReadOnlyList<string> PublishOutboundFailure(
        OrderId orderId,
        OrderStatus coreStatus,
        string? errorMessage,
        int? brokerStatus = null)
    {
        var mapping = FubonOutboundErrorMapper.MapOutboundFailure(orderId, coreStatus, errorMessage, brokerStatus);
        Publish(mapping);
        return mapping.Alerts;
    }

    private void Publish(FubonBrokerStatusMapper.MappingResult mapping)
    {
        foreach (var ingress in mapping.IngressEvents)
        {
            _postIngress(ingress);
        }
    }
}