using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

public interface IStrategy
{
    string StrategyId { get; }

    void OnStart(IStrategyContext context);

    void OnQuote(QuoteTick quote);

    void OnTrade(TradeTick trade);

    void OnBar(Bar bar);

    void OnOrderEvent(OrderEvent orderEvent);

    void OnStop();
}