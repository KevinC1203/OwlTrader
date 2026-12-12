namespace QuantTrading.Core.EventLoop;

public sealed record CoreIngressLatencyObserved(TimeSpan IngressAge, CoreIngressHealthLevel Level);