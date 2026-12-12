namespace QuantTrading.Adapters.Fubon;

using QuantTrading.Domain;

/// <summary>Maps synchronous PlaceOrder/CancelOrder failures (docs/integrations/fubon-execution.md §6).</summary>
public static class FubonOutboundErrorMapper
{
    private static readonly HashSet<string> ConfirmedRejectSubstrings = new(StringComparer.Ordinal);

    public static void RegisterConfirmedRejectSubstring(string substring)
    {
        if (string.IsNullOrWhiteSpace(substring))
        {
            throw new ArgumentException("Confirmed reject substring cannot be empty.", nameof(substring));
        }

        ConfirmedRejectSubstrings.Add(substring);
    }

    public static void ClearConfirmedRejectRegistryForTests() => ConfirmedRejectSubstrings.Clear();

    public static FubonBrokerStatusMapper.MappingResult MapOutboundFailure(
        OrderId orderId,
        OrderStatus coreStatus,
        string? errorMessage,
        int? brokerStatus = null)
    {
        if (brokerStatus is not null)
        {
            return FubonBrokerStatusMapper.Map(brokerStatus.Value, orderId, coreStatus, 0, errorMessage);
        }

        if (!string.IsNullOrWhiteSpace(errorMessage)
            && ConfirmedRejectSubstrings.Any(s => errorMessage.Contains(s, StringComparison.Ordinal))
            && coreStatus == OrderStatus.PendingSubmit)
        {
            return FubonBrokerStatusMapper.MappingResult.WithIngress(
                FubonBrokerStatusMapper.FubonMappedAction.ToRejected,
                [new BrokerOrderRejectedIngress(orderId, errorMessage)]);
        }

        return FubonBrokerStatusMapper.MappingResult.WithIngress(
            FubonBrokerStatusMapper.FubonMappedAction.ToUnknown,
            [new BrokerOrderUnknownIngress(orderId, errorMessage ?? "Outbound failure without documented reject message.")]);
    }
}