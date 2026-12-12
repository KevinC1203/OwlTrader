namespace QuantTrading.DataEngine;

using QuantTrading.Abstractions;
using QuantTrading.Cache;
using QuantTrading.Domain;

public sealed class DataEngine : IDataEngine
{
    private readonly MarketDataCache _cache;
    private readonly Dictionary<InstrumentId, OneMinuteBarAggregator> _barAggregators = new();
    private readonly Action<MarketDataEvent>? _publish;
    private readonly Action _assertCoreThread;

    public DataEngine(
        MarketDataCache cache,
        Action<MarketDataEvent>? publish = null,
        Action? assertCoreThread = null)
    {
        _cache = cache;
        _publish = publish;
        _assertCoreThread = assertCoreThread ?? (() => { });
    }

    public MarketDataView CreateView() => new(_cache);

    public void Subscribe(InstrumentId instrumentId, MarketDataType dataType) =>
        _cache.Subscribe(instrumentId, dataType);

    public void Unsubscribe(InstrumentId instrumentId, MarketDataType dataType) =>
        _cache.Unsubscribe(instrumentId, dataType);

    /// <summary>Call after market-data WebSocket reconnect; serial reset becomes a gap (REQ-001 AC-05).</summary>
    public void NotifyMarketDataReconnect(InstrumentId instrumentId)
    {
        _assertCoreThread.Invoke();
        _cache.ResetSourceSequenceAfterReconnect(instrumentId);
        if (_publish is not null)
        {
            var envelope = new EventEnvelope
            {
                EventId = EventId.New(),
                EventTimestampNs = 0,
                ReceiveTimestampNs = 0,
                Source = "DataEngine",
            };
            PublishGap(instrumentId, envelope);
        }
    }

    public void Process(MarketDataEvent marketDataEvent)
    {
        _assertCoreThread.Invoke();
        ArgumentNullException.ThrowIfNull(marketDataEvent);

        switch (marketDataEvent)
        {
            case QuoteMarketDataEvent quoteEvent:
                ProcessQuote(quoteEvent);
                break;
            case TradeMarketDataEvent tradeEvent:
                ProcessTrade(tradeEvent);
                break;
            case BarMarketDataEvent barEvent:
                ProcessBar(barEvent);
                break;
            default:
                break;
        }
    }

    private void ProcessQuote(QuoteMarketDataEvent quoteEvent)
    {
        var quote = quoteEvent.Quote;
        if (!_cache.IsSubscribed(quote.InstrumentId, MarketDataType.Quote))
        {
            return;
        }

        if (quote.SourceSequence is long seq)
        {
            if (!_cache.TryAdvanceSourceSequence(quote.InstrumentId, seq, out var gapDetected))
            {
                return;
            }

            if (gapDetected)
            {
                PublishGap(quote.InstrumentId, quoteEvent.Envelope);
            }
        }

        _cache.SetLastQuote(quote);
    }

    private void ProcessTrade(TradeMarketDataEvent tradeEvent)
    {
        var trade = tradeEvent.Trade;
        if (trade.SourceSequence is long seq)
        {
            if (!_cache.TryAdvanceSourceSequence(trade.InstrumentId, seq, out var gap))
            {
                return;
            }

            if (gap)
            {
                PublishGap(trade.InstrumentId, tradeEvent.Envelope);
            }
        }

        if (!trade.IsTrial && _cache.IsSubscribed(trade.InstrumentId, MarketDataType.Trade))
        {
            _cache.SetLastTrade(trade);
        }

        if (_cache.IsSubscribed(trade.InstrumentId, MarketDataType.Bar) && !trade.IsTrial)
        {
            var aggregator = GetAggregator(trade.InstrumentId);
            foreach (var bar in aggregator.OnTrade(trade))
            {
                BarInvariants.Validate(bar);
                _cache.SetLastBar(bar);
                var kind = bar.IsClosed ? MarketDataEventKind.BarClosed : MarketDataEventKind.BarUpdated;
                PublishBar(bar, kind, tradeEvent.Envelope);
            }
        }
    }

    private void ProcessBar(BarMarketDataEvent barEvent)
    {
        var bar = barEvent.Bar;
        if (!_cache.IsSubscribed(bar.InstrumentId, MarketDataType.Bar))
        {
            return;
        }

        BarInvariants.Validate(bar);
        _cache.SetLastBar(bar);
    }

    private OneMinuteBarAggregator GetAggregator(InstrumentId instrumentId)
    {
        if (!_barAggregators.TryGetValue(instrumentId, out var aggregator))
        {
            aggregator = new OneMinuteBarAggregator();
            _barAggregators[instrumentId] = aggregator;
        }

        return aggregator;
    }

    private void PublishBar(Bar bar, MarketDataEventKind kind, EventEnvelope causation)
    {
        if (_publish is null)
        {
            return;
        }

        var envelope = new EventEnvelope
        {
            EventId = EventId.New(),
            EventTimestampNs = bar.EndTimestamp.Value,
            ReceiveTimestampNs = causation.ReceiveTimestampNs,
            Source = "DataEngine",
            CausationId = causation.EventId.Value,
        };
        _publish(new BarMarketDataEvent
        {
            Envelope = envelope,
            Kind = kind,
            Bar = bar,
        });
    }

    private void PublishGap(InstrumentId instrumentId, EventEnvelope causation)
    {
        if (_publish is null)
        {
            return;
        }

        _cache.MarkGap(instrumentId);
        var envelope = new EventEnvelope
        {
            EventId = EventId.New(),
            EventTimestampNs = causation.EventTimestampNs,
            ReceiveTimestampNs = causation.ReceiveTimestampNs,
            Source = "DataEngine",
            CausationId = causation.EventId.Value,
        };
        _publish(new BarMarketDataEvent
        {
            Envelope = envelope,
            Kind = MarketDataEventKind.DataGapDetected,
            Bar = new Bar
            {
                InstrumentId = instrumentId,
                BarType = BarAggregation.OneMinute,
                Open = Price.Zero,
                High = Price.Zero,
                Low = Price.Zero,
                Close = Price.Zero,
                Volume = Quantity.Zero,
                StartTimestamp = new UtcNanoseconds(causation.EventTimestampNs),
                EndTimestamp = new UtcNanoseconds(causation.EventTimestampNs + 1),
                IsClosed = false,
                Source = "gap-marker",
            },
        });
    }
}