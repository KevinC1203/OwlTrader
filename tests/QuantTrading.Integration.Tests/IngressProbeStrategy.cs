namespace QuantTrading.Integration.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

internal sealed class IngressProbeStrategy : IStrategy
{
    public string StrategyId => "ingress-probe";

    public void OnStart(IStrategyContext context) { }

    public void OnBar(Bar bar) { }

    public void OnOrderEvent(OrderEvent evt) { }

    public void OnQuote(QuoteTick quote) { }

    public void OnTrade(TradeTick trade) { }

    public void OnStop() { }
}