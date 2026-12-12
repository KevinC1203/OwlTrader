namespace QuantTrading.Adapters.Fubon;

using QuantTrading.Domain;

/// <summary>Maps Fubon <c>status</c> integers to core ingress (docs/integrations/fubon-execution.md §3).</summary>
public static class FubonBrokerStatusMapper
{
    public sealed record MappingResult(
        FubonMappedAction Action,
        IReadOnlyList<IExecutionIngressEvent> IngressEvents,
        IReadOnlyList<string> Alerts)
    {
        public static MappingResult NoChange(IReadOnlyList<string>? alerts = null) =>
            new(FubonMappedAction.NoChange, [], alerts ?? []);

        public static MappingResult AlertsOnly(params string[] alerts) =>
            new(FubonMappedAction.AlertOnly, [], alerts);

        public static MappingResult WithIngress(
            FubonMappedAction action,
            IReadOnlyList<IExecutionIngressEvent> ingress,
            params string[] alerts) =>
            new(action, ingress, alerts);
    }

    public enum FubonMappedAction
    {
        NoChange = 0,
        ToAccepted = 1,
        ToPartiallyFilled = 2,
        ToUnknown = 3,
        ToRejected = 4,
        ToCanceled = 5,
        ToCancelFailed = 6,
        RemainderCanceled = 7,
        AwaitingFillDetails = 8,
        AlertOnly = 9,
    }

    public static MappingResult Map(
        int brokerStatus,
        OrderId orderId,
        OrderStatus coreStatus,
        decimal brokerFilledLot,
        string? errorMessage = null)
    {
        return brokerStatus switch
        {
            0 => MappingResult.AlertsOnly("Fubon status 0 (reserved order) is not supported."),
            4 or 8 => MappingResult.NoChange(),
            9 => MappingResult.WithIngress(
                FubonMappedAction.ToUnknown,
                [new BrokerOrderUnknownIngress(orderId, "Fubon status 9 (backend timeout).")]),
            10 => MapStatus10(orderId, coreStatus, brokerFilledLot),
            19 or 29 => MappingResult.AlertsOnly($"Unexpected Fubon amend status {brokerStatus}."),
            30 when coreStatus == OrderStatus.PendingCancel => MappingResult.WithIngress(
                FubonMappedAction.ToCanceled,
                [new BrokerCancelSucceededIngress(orderId)]),
            30 => MappingResult.WithIngress(
                FubonMappedAction.RemainderCanceled,
                [new BrokerRemainderCanceledIngress(orderId)],
                "Fubon status 30 received outside PendingCancel; treating as remainder cancel."),
            39 when coreStatus == OrderStatus.PendingCancel => MappingResult.WithIngress(
                FubonMappedAction.ToCancelFailed,
                [new BrokerCancelFailedIngress(orderId)]),
            39 => MappingResult.AlertsOnly("Fubon status 39 (cancel failed) ignored outside PendingCancel."),
            40 => MappingResult.WithIngress(
                FubonMappedAction.RemainderCanceled,
                [new BrokerRemainderCanceledIngress(orderId)]),
            50 => new MappingResult(
                FubonMappedAction.AwaitingFillDetails,
                [],
                ["Fubon status 50 (fully filled) awaiting fill detail ingestion."]),
            90 when coreStatus == OrderStatus.PendingSubmit =>
                string.IsNullOrWhiteSpace(errorMessage)
                    ? MappingResult.WithIngress(
                        FubonMappedAction.ToRejected,
                        [new BrokerOrderRejectedIngress(orderId)],
                        "Fubon status 90 without errorMessage.")
                    : MappingResult.WithIngress(
                        FubonMappedAction.ToRejected,
                        [new BrokerOrderRejectedIngress(orderId, errorMessage)]),
            90 when coreStatus == OrderStatus.PendingCancel => MappingResult.WithIngress(
                FubonMappedAction.ToUnknown,
                [new BrokerOrderUnknownIngress(orderId, "Fubon status 90 during cancel; reconcile.")]),
            90 => MappingResult.WithIngress(
                FubonMappedAction.ToUnknown,
                [new BrokerOrderUnknownIngress(orderId, "Fubon status 90 in unexpected state.")]),
            _ => MappingResult.WithIngress(
                FubonMappedAction.ToUnknown,
                [new BrokerOrderUnknownIngress(orderId, $"Unlisted Fubon status {brokerStatus}.")],
                $"Unlisted Fubon status {brokerStatus}."),
        };
    }

    private static MappingResult MapStatus10(OrderId orderId, OrderStatus coreStatus, decimal brokerFilledLot)
    {
        if (coreStatus == OrderStatus.PendingCancel)
        {
            return MappingResult.NoChange();
        }

        if (brokerFilledLot <= 0)
        {
            return MappingResult.WithIngress(
                FubonMappedAction.ToAccepted,
                [new BrokerOrderAcceptedIngress(orderId)]);
        }

        // filledLot is reconciliation-only; request sync when broker reports partial working.
        return MappingResult.WithIngress(
            FubonMappedAction.ToPartiallyFilled,
            [new BrokerOrderAcceptedIngress(orderId)],
            "Fubon status 10 with filledLot>0; reconcile fill details before PartiallyFilled.");
    }
}