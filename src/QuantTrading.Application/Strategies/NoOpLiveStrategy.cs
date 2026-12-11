namespace QuantTrading.Application.Strategies;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

internal sealed class NoOpLiveStrategy : IStrategy
{
    public string StrategyId => "noop-live";

    public void OnStart(IStrategyContext context)
    {
    }

    public void OnQuote(QuoteTick quote)
    {
    }

    public void OnTrade(TradeTick trade)
    {
    }

    public void OnBar(Bar bar)
    {
    }

    public void OnOrderEvent(OrderEvent orderEvent)
    {
    }

    public void OnStop()
    {
    }
}