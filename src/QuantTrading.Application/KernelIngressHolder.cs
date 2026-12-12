namespace QuantTrading.Application;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

internal sealed class KernelIngressHolder
{
    public ITradingKernel? Kernel { get; set; }

    public void PostExecution(IExecutionIngressEvent ingress) =>
        Kernel?.Post(ingress);

    public void PostMarket(MarketDataEvent marketEvent) =>
        Kernel?.Post(marketEvent);
}