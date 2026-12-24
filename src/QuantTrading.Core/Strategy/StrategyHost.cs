namespace QuantTrading.Core.Strategy;

using QuantTrading.Abstractions;
using QuantTrading.Domain;
using QuantTrading.Strategy;

public sealed class StrategyHost
{
    private IStrategy? _strategy;
    private IStrategyContext? _context;

    public void Attach(IStrategy strategy, IStrategyContext context)
    {
        _strategy = strategy;
        _context = context;
        _strategy.OnStart(context);
    }

    public void Detach()
    {
        _strategy?.OnStop();
        _strategy = null;
        _context = null;
    }

    public void OnMarketData(MarketDataEvent marketDataEvent)
    {
        if (_strategy is null)
        {
            return;
        }

        switch (marketDataEvent)
        {
            case QuoteMarketDataEvent quote when quote.Kind == MarketDataEventKind.QuoteReceived:
                _strategy.OnQuote(quote.Quote);
                break;
            case TradeMarketDataEvent trade when trade.Kind == MarketDataEventKind.TradeReceived:
                _strategy.OnTrade(trade.Trade);
                break;
            case BarMarketDataEvent barEvent when barEvent.Kind == MarketDataEventKind.BarClosed:
                _strategy.OnBar(barEvent.Bar);
                break;
            case BarMarketDataEvent barUpdate when barUpdate.Kind == MarketDataEventKind.BarUpdated:
                if (_strategy is StrategyBase tickStrategy && tickStrategy.EvaluateOnTick)
                {
                    tickStrategy.OnBar(barUpdate.Bar);
                }

                break;
        }
    }

    public void OnOrderEvent(OrderEvent orderEvent) => _strategy?.OnOrderEvent(orderEvent);
}