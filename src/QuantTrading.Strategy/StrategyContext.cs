namespace QuantTrading.Strategy;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class StrategyContext : IStrategyContext
{
    private readonly Action<InstrumentId, MarketDataType> _subscribe;
    private readonly Action<OrderRequest> _submitOrder;
    private readonly Action<OrderId> _cancelOrder;

    public StrategyContext(
        IClock clock,
        IMarketDataView marketData,
        IPortfolioView portfolio,
        Action<InstrumentId, MarketDataType> subscribe,
        Action<OrderRequest> submitOrder,
        Action<OrderId> cancelOrder)
    {
        Clock = clock;
        MarketData = marketData;
        Portfolio = portfolio;
        _subscribe = subscribe;
        _submitOrder = submitOrder;
        _cancelOrder = cancelOrder;
    }

    public IClock Clock { get; }

    public IMarketDataView MarketData { get; }

    public IPortfolioView Portfolio { get; }

    public void Subscribe(InstrumentId instrumentId, MarketDataType dataType)
    {
        if (dataType == MarketDataType.Bar)
        {
            return;
        }

        _subscribe(instrumentId, dataType);
    }

    public void SubmitOrder(OrderRequest request) => _submitOrder(request);

    public void CancelOrder(OrderId orderId) => _cancelOrder(orderId);

    public void Log(StrategyLogLevel level, string message)
    {
        _ = level;
        _ = message;
    }
}