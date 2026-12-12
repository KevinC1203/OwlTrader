using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

public interface IMarketDataView
{
    QuoteTick? GetLastQuote(InstrumentId instrumentId);

    TradeTick? GetLastTrade(InstrumentId instrumentId);

    Bar? GetLastBar(InstrumentId instrumentId, BarType barType);
}