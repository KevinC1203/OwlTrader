namespace QuantTrading.Adapters.Fubon.Tests;

using QuantTrading.Domain;

public sealed class FubonBrokerStatusMapperTests
{
    private static readonly OrderId OrderId = new("ord-1");

    [Fact]
    public void REQ008_STM_F01_Status0_alerts_without_ingress()
    {
        var result = FubonBrokerStatusMapper.Map(0, OrderId, OrderStatus.PendingSubmit, 0);
        Assert.Equal(FubonBrokerStatusMapper.FubonMappedAction.AlertOnly, result.Action);
        Assert.Empty(result.IngressEvents);
        Assert.NotEmpty(result.Alerts);
    }

    [Fact]
    public void REQ008_STM_F02_Status8_from_PendingSubmit_no_change()
    {
        var result = FubonBrokerStatusMapper.Map(8, OrderId, OrderStatus.PendingSubmit, 0);
        Assert.Equal(FubonBrokerStatusMapper.FubonMappedAction.NoChange, result.Action);
        Assert.Empty(result.IngressEvents);
    }

    [Fact]
    public void REQ008_STM_F03_Status9_maps_to_Unknown()
    {
        var result = FubonBrokerStatusMapper.Map(9, OrderId, OrderStatus.PendingSubmit, 0);
        Assert.Equal(FubonBrokerStatusMapper.FubonMappedAction.ToUnknown, result.Action);
        Assert.Single(result.IngressEvents);
        Assert.IsType<BrokerOrderUnknownIngress>(result.IngressEvents[0]);
    }

    [Fact]
    public void REQ008_STM_F04_Status10_filledLot_zero_maps_Accepted()
    {
        var result = FubonBrokerStatusMapper.Map(10, OrderId, OrderStatus.PendingSubmit, 0);
        Assert.Equal(FubonBrokerStatusMapper.FubonMappedAction.ToAccepted, result.Action);
        Assert.IsType<BrokerOrderAcceptedIngress>(result.IngressEvents[0]);
    }

    [Fact]
    public void REQ008_STM_F05_Status10_filledLot_positive_partial_action()
    {
        var result = FubonBrokerStatusMapper.Map(10, OrderId, OrderStatus.PendingSubmit, 2);
        Assert.Equal(FubonBrokerStatusMapper.FubonMappedAction.ToPartiallyFilled, result.Action);
        Assert.IsType<BrokerOrderAcceptedIngress>(result.IngressEvents[0]);
        Assert.Contains(result.Alerts, a => a.Contains("reconcile", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void REQ008_STM_F04_PendingCancel_status10_does_not_regress()
    {
        var result = FubonBrokerStatusMapper.Map(10, OrderId, OrderStatus.PendingCancel, 0);
        Assert.Equal(FubonBrokerStatusMapper.FubonMappedAction.NoChange, result.Action);
        Assert.Empty(result.IngressEvents);
    }

    [Fact]
    public void REQ008_STM_F06_Status30_from_PendingCancel_maps_cancel_succeeded()
    {
        var result = FubonBrokerStatusMapper.Map(30, OrderId, OrderStatus.PendingCancel, 0);
        Assert.Equal(FubonBrokerStatusMapper.FubonMappedAction.ToCanceled, result.Action);
        Assert.IsType<BrokerCancelSucceededIngress>(result.IngressEvents[0]);
    }

    [Fact]
    public void REQ008_STM_F07_Status39_from_PendingCancel_maps_cancel_failed()
    {
        var result = FubonBrokerStatusMapper.Map(39, OrderId, OrderStatus.PendingCancel, 0);
        Assert.Equal(FubonBrokerStatusMapper.FubonMappedAction.ToCancelFailed, result.Action);
        Assert.IsType<BrokerCancelFailedIngress>(result.IngressEvents[0]);
    }

    [Fact]
    public void REQ008_STM_F08_Status40_maps_remainder_canceled()
    {
        var result = FubonBrokerStatusMapper.Map(40, OrderId, OrderStatus.Accepted, 0);
        Assert.Equal(FubonBrokerStatusMapper.FubonMappedAction.RemainderCanceled, result.Action);
        Assert.IsType<BrokerRemainderCanceledIngress>(result.IngressEvents[0]);
    }

    [Fact]
    public void REQ008_STM_F09_Status50_awaits_fill_details()
    {
        var result = FubonBrokerStatusMapper.Map(50, OrderId, OrderStatus.Accepted, 0);
        Assert.Equal(FubonBrokerStatusMapper.FubonMappedAction.AwaitingFillDetails, result.Action);
        Assert.Empty(result.IngressEvents);
    }

    [Fact]
    public void REQ008_STM_F10_Status90_from_PendingSubmit_maps_rejected()
    {
        var result = FubonBrokerStatusMapper.Map(90, OrderId, OrderStatus.PendingSubmit, 0, "broker fail");
        Assert.Equal(FubonBrokerStatusMapper.FubonMappedAction.ToRejected, result.Action);
        Assert.IsType<BrokerOrderRejectedIngress>(result.IngressEvents[0]);
    }

    [Fact]
    public void REQ008_STM_F12_Status90_from_PendingCancel_maps_Unknown()
    {
        var result = FubonBrokerStatusMapper.Map(90, OrderId, OrderStatus.PendingCancel, 0);
        Assert.Equal(FubonBrokerStatusMapper.FubonMappedAction.ToUnknown, result.Action);
        Assert.IsType<BrokerOrderUnknownIngress>(result.IngressEvents[0]);
    }

    [Fact]
    public void REQ008_STM_F11_Status19_alerts_only()
    {
        var result = FubonBrokerStatusMapper.Map(19, OrderId, OrderStatus.Accepted, 0);
        Assert.Equal(FubonBrokerStatusMapper.FubonMappedAction.AlertOnly, result.Action);
        Assert.Empty(result.IngressEvents);
    }

    [Fact]
    public void REQ008_STM_F_Unlisted_status_maps_Unknown_with_alert()
    {
        var result = FubonBrokerStatusMapper.Map(77, OrderId, OrderStatus.PendingSubmit, 0);
        Assert.Equal(FubonBrokerStatusMapper.FubonMappedAction.ToUnknown, result.Action);
        Assert.IsType<BrokerOrderUnknownIngress>(result.IngressEvents[0]);
        Assert.Contains(result.Alerts, a => a.Contains("77", StringComparison.Ordinal));
    }

    [Fact]
    public void REQ002_AC19_Outbound_unmapped_error_maps_Unknown()
    {
        var result = FubonOutboundErrorMapper.MapOutboundFailure(OrderId, OrderStatus.PendingSubmit, "mystery");
        Assert.Equal(FubonBrokerStatusMapper.FubonMappedAction.ToUnknown, result.Action);
        Assert.IsType<BrokerOrderUnknownIngress>(result.IngressEvents[0]);
    }
}