namespace QuantTrading.Backtest.Strategies;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class LimitOnFirstTradeStrategy : IStrategy
{
    private readonly InstrumentId _instrumentId;
    private readonly Price _limitPrice;
    private readonly AccountId _accountId;
    private IStrategyContext? _context;
    private bool _submitted;

    public LimitOnFirstTradeStrategy(InstrumentId instrumentId, decimal limitPrice, AccountId? accountId = null)
    {
        _instrumentId = instrumentId;
        _limitPrice = new Price(limitPrice);
        _accountId = accountId ?? new AccountId("backtest");
    }

    public string StrategyId => "limit-on-first-trade";

    public void OnStart(IStrategyContext context)
    {
        _context = context;
        context.Subscribe(_instrumentId, MarketDataType.Trade);
    }

    public void OnQuote(QuoteTick quote)
    {
    }

    public void OnTrade(TradeTick trade)
    {
        if (_submitted || _context is null || trade.InstrumentId != _instrumentId)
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
            AccountId = _accountId,
            ClientOrderId = new ClientOrderId("btlimit001"),
        });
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