namespace QuantTrading.Core.EventLoop;

/// <summary>Operational ingress latency thresholds (ADR-002).</summary>
public static class CoreIngressSla
{
    public const int WarnLatencyMilliseconds = 500;

    public const int CriticalLatencyMilliseconds = 2000;

    public static CoreIngressHealthLevel EvaluateLatency(TimeSpan ingressAge)
    {
        var ms = ingressAge.TotalMilliseconds;
        if (ms >= CriticalLatencyMilliseconds)
        {
            return CoreIngressHealthLevel.Critical;
        }

        if (ms >= WarnLatencyMilliseconds)
        {
            return CoreIngressHealthLevel.Warn;
        }

        return CoreIngressHealthLevel.Ok;
    }
}

public enum CoreIngressHealthLevel
{
    Ok = 0,
    Warn = 1,
    Critical = 2,
}