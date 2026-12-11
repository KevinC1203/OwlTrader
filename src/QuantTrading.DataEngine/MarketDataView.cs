namespace QuantTrading.DataEngine;

using QuantTrading.Abstractions;
using QuantTrading.Cache;
using QuantTrading.Domain;

public sealed class MarketDataView : IMarketDataView
{
    private readonly MarketDataCache _cache;

    public MarketDataView(MarketDataCache cache) => _cache = cache;

    public QuoteTick? GetLastQuote(InstrumentId instrumentId) => _cache.GetLastQuote(instrumentId);

    public TradeTick? GetLastTrade(InstrumentId instrumentId) => _cache.GetLastTrade(instrumentId);

    public Bar? GetLastBar(InstrumentId instrumentId, BarType barType) =>
        _cache.GetLastBar(instrumentId, barType);
}