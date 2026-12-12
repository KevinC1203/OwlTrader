using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

public interface IDataEngine
{
    void Subscribe(InstrumentId instrumentId, MarketDataType dataType);

    void Unsubscribe(InstrumentId instrumentId, MarketDataType dataType);

    void Process(MarketDataEvent marketDataEvent);
}