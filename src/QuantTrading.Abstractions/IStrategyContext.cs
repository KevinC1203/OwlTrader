using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

public interface IStrategyContext
{
    IClock Clock { get; }

    IMarketDataView MarketData { get; }

    IPortfolioView Portfolio { get; }

    void Subscribe(InstrumentId instrumentId, MarketDataType dataType);

    void SubmitOrder(OrderRequest request);

    void CancelOrder(OrderId orderId);

    void Log(StrategyLogLevel level, string message);
}