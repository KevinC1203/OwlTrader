namespace QuantTrading.Cache;

using QuantTrading.Domain;

public sealed class MarketDataCache
{
    private readonly Dictionary<InstrumentId, QuoteTick> _lastQuotes = new();
    private readonly Dictionary<InstrumentId, TradeTick> _lastTrades = new();
    private readonly Dictionary<(InstrumentId, BarType), Bar> _lastBars = new();
    private readonly HashSet<(InstrumentId, MarketDataType)> _subscriptions = new();
    private readonly object _subscriptionGate = new();
    private readonly Dictionary<InstrumentId, long> _lastSourceSequence = new();
    private readonly HashSet<InstrumentId> _gapDetected = new();

    public void Subscribe(InstrumentId instrumentId, MarketDataType dataType)
    {
        lock (_subscriptionGate)
        {
            _subscriptions.Add((instrumentId, dataType));
        }
    }

    public void Unsubscribe(InstrumentId instrumentId, MarketDataType dataType)
    {
        lock (_subscriptionGate)
        {
            _subscriptions.Remove((instrumentId, dataType));
        }
    }

    public bool IsSubscribed(InstrumentId instrumentId, MarketDataType dataType)
    {
        lock (_subscriptionGate)
        {
            return _subscriptions.Contains((instrumentId, dataType));
        }
    }

    public void SetLastQuote(QuoteTick quote) => _lastQuotes[quote.InstrumentId] = quote;

    public void SetLastTrade(TradeTick trade) => _lastTrades[trade.InstrumentId] = trade;

    public void SetLastBar(Bar bar) => _lastBars[(bar.InstrumentId, bar.BarType)] = bar;

    public QuoteTick? GetLastQuote(InstrumentId instrumentId) =>
        _lastQuotes.TryGetValue(instrumentId, out var quote) ? quote : null;

    public TradeTick? GetLastTrade(InstrumentId instrumentId) =>
        _lastTrades.TryGetValue(instrumentId, out var trade) ? trade : null;

    public Bar? GetLastBar(InstrumentId instrumentId, BarType barType) =>
        _lastBars.TryGetValue((instrumentId, barType), out var bar) ? bar : null;

    public bool TryAdvanceSourceSequence(InstrumentId instrumentId, long sourceSequence, out bool gapDetected)
    {
        gapDetected = false;
        if (!_lastSourceSequence.TryGetValue(instrumentId, out var last))
        {
            _lastSourceSequence[instrumentId] = sourceSequence;
            return true;
        }

        if (sourceSequence == last)
        {
            return false;
        }

        if (sourceSequence < last)
        {
            return false;
        }

        if (sourceSequence > last + 1)
        {
            gapDetected = true;
            _gapDetected.Add(instrumentId);
        }

        _lastSourceSequence[instrumentId] = sourceSequence;
        return true;
    }

    public bool HasGap(InstrumentId instrumentId) => _gapDetected.Contains(instrumentId);

    public void MarkGap(InstrumentId instrumentId) => _gapDetected.Add(instrumentId);

    public void ClearGap(InstrumentId instrumentId) => _gapDetected.Remove(instrumentId);

    /// <summary>Reset serial tracking after reconnect; marks gap per REQ-001 §4.</summary>
    public void ResetSourceSequenceAfterReconnect(InstrumentId instrumentId)
    {
        if (_lastSourceSequence.Remove(instrumentId))
        {
            MarkGap(instrumentId);
        }
    }
}