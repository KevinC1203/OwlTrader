namespace QuantTrading.Application;

using QuantTrading.Core.Kernel;
using QuantTrading.Domain;

internal sealed class KernelIngressHolder
{
    public TradingKernel? Kernel { get; set; }

    public void PostExecution(IExecutionIngressEvent ingress) =>
        Kernel?.Post(ingress);

    public void PostMarket(MarketDataEvent marketEvent) =>
        Kernel?.Post(marketEvent);
}