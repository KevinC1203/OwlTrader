namespace QuantTrading.Core.Tests;

using QuantTrading.Core.EventLoop;

public sealed class CoreIngressSlaTests
{
    [Fact]
    public void ADR002_ingress_sla_warns_at_500ms()
    {
        Assert.Equal(
            CoreIngressHealthLevel.Warn,
            CoreIngressSla.EvaluateLatency(TimeSpan.FromMilliseconds(500)));
    }

    [Fact]
    public void ADR002_ingress_sla_critical_at_2000ms_halts_new_orders_path()
    {
        Assert.Equal(
            CoreIngressHealthLevel.Critical,
            CoreIngressSla.EvaluateLatency(TimeSpan.FromMilliseconds(2000)));
    }
}