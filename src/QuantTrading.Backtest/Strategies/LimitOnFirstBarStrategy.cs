namespace QuantTrading.Backtest.Strategies;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class LimitOnFirstBarStrategy : IStrategy
{
    private readonly InstrumentId _instrumentId;
    private readonly Price _limitPrice;
    private IStrategyContext? _context;
    private bool _submitted;

    public LimitOnFirstBarStrategy(InstrumentId instrumentId, decimal limitPrice)
    {
        _instrumentId = instrumentId;
        _limitPrice = new Price(limitPrice);
    }

    public string StrategyId => "limit-next-bar";

    public void OnStart(IStrategyContext context)
    {
        _context = context;
        context.Subscribe(_instrumentId, MarketDataType.Bar);
    }

    public void OnQuote(QuoteTick quote)
    {
    }

    public void OnTrade(TradeTick trade)
    {
    }

    public void OnBar(Bar bar)
    {
        if (_submitted || _context is null || bar.InstrumentId != _instrumentId)
        {
            return;
        }

        _submitted = true;
        _context.SubmitOrder(new OrderRequest
        {
            InstrumentId = _instrumentId,
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            Quantity = new Quantity(1),
            LimitPrice = _limitPrice,
            StrategyId = new StrategyId(StrategyId),
            AccountId = new AccountId("backtest"),
            ClientOrderId = new ClientOrderId("btlimit001"),
        });
    }

    public void OnOrderEvent(OrderEvent orderEvent)
    {
    }

    public void OnStop()
    {
    }
}