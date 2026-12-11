namespace QuantTrading.Backtest.Strategies;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class NoOpStrategy(string strategyId) : IStrategy
{
    public string StrategyId { get; } = strategyId;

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