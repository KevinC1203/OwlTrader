namespace QuantTrading.Adapters.Fubon;

using System.Collections.Concurrent;
using System.Text.Json;
using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class FubonNeoMarketDataClient : IDataClient, IMarketDataPoolHealthProvider, IAsyncDisposable
{
    private readonly FubonNeoSession? _session;
    private readonly Action<MarketDataEvent> _postIngress;
    private readonly IInstrumentSpecificationSource? _specifications;
    private readonly Func<UtcNanoseconds> _clock;
    private readonly FubonNeoWebSocketPool _pool;
    private readonly HashSet<(InstrumentId Id, MarketDataType Type, bool AfterHours)> _subscriptions = new();
    private readonly ConcurrentDictionary<string, InstrumentId> _canonicalByBrokerSymbol = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private volatile bool _connected;

    public FubonNeoMarketDataClient(
        FubonNeoSession session,
        Action<MarketDataEvent> postIngress,
        Func<UtcNanoseconds>? clock = null,
        IInstrumentSpecificationSource? specifications = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(postIngress);
        _session = session;
        _postIngress = postIngress;
        _specifications = specifications;
        _clock = clock ?? (() => new UtcNanoseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L));
        _pool = new FubonNeoWebSocketPool(
            () => FubonSdkFutOptWebSocketClient.CreateFromSession(_session),
            HandleMessage);
    }

    internal FubonNeoMarketDataClient(
        Func<IFubonFutOptWebSocketClient> clientFactory,
        Action<MarketDataEvent> postIngress,
        Func<UtcNanoseconds>? clock = null,
        IInstrumentSpecificationSource? specifications = null,
        int maxSubscriptionsPerShard = FubonNeoWebSocketPool.DefaultMaxSubscriptionsPerShard,
        int maxShards = FubonNeoWebSocketPool.DefaultMaxShards)
    {
        ArgumentNullException.ThrowIfNull(clientFactory);
        ArgumentNullException.ThrowIfNull(postIngress);
        _postIngress = postIngress;
        _specifications = specifications;
        _clock = clock ?? (() => new UtcNanoseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L));
        _pool = new FubonNeoWebSocketPool(
            clientFactory,
            HandleMessage,
            maxSubscriptionsPerShard: maxSubscriptionsPerShard,
            maxShards: maxShards);
    }

    public FubonWebSocketPoolHealth GetPoolHealth() => _pool.GetHealth();

    public MarketDataPoolHealthSnapshot GetMarketDataPoolHealth()
    {
        var health = _pool.GetHealth();
        return new MarketDataPoolHealthSnapshot(
            ActiveShards: health.ActiveShards,
            MaxShards: health.MaxShards,
            TotalSubscriptions: health.TotalSubscriptions,
            CapacitySubscriptions: health.CapacitySubscriptions,
            Shards: health.Shards
                .Select(static s => new MarketDataShardHealthSnapshot(
                    s.ShardIndex,
                    s.State,
                    s.SubscriptionCount,
                    s.MaxSubscriptions,
                    s.LastMessageUtc,
                    s.ReconnectCount))
                .ToList());
    }

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        _session?.Connect();
        await _pool.ConnectAsync(cancellationToken).ConfigureAwait(false);
        _connected = true;
        await ResubscribeAllAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        _connected = false;
        await _pool.DisconnectAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task SubscribeAsync(
        InstrumentId instrumentId,
        MarketDataType dataType,
        CancellationToken cancellationToken) =>
        SubscribeAsync(instrumentId, dataType, afterHours: false, cancellationToken);

    public async Task SubscribeAsync(
        InstrumentId instrumentId,
        MarketDataType dataType,
        bool afterHours,
        CancellationToken cancellationToken)
    {
        var brokerSymbol = FubonInstrumentSymbols.ResolveMarketDataSymbol(_specifications, instrumentId)
            ?? instrumentId.Value;
        bool added;
        lock (_gate)
        {
            added = _subscriptions.Add((instrumentId, dataType, afterHours));
            _canonicalByBrokerSymbol[brokerSymbol] = instrumentId;
        }

        if (!_connected || dataType is not (MarketDataType.Trade or MarketDataType.Quote))
        {
            return;
        }

        try
        {
            await _pool.SubscribeAsync(brokerSymbol, dataType, afterHours, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            if (added)
            {
                lock (_gate)
                {
                    _subscriptions.Remove((instrumentId, dataType, afterHours));
                    RefreshBrokerSymbolMappingLocked(brokerSymbol);
                }
            }

            throw;
        }
    }

    public Task UnsubscribeAsync(
        InstrumentId instrumentId,
        MarketDataType dataType,
        CancellationToken cancellationToken) =>
        UnsubscribeAsync(instrumentId, dataType, afterHours: null, cancellationToken);

    public async Task UnsubscribeAsync(
        InstrumentId instrumentId,
        MarketDataType dataType,
        bool? afterHours,
        CancellationToken cancellationToken)
    {
        var brokerSymbol = FubonInstrumentSymbols.ResolveMarketDataSymbol(_specifications, instrumentId)
            ?? instrumentId.Value;
        List<bool> sessionsToRemove;
        lock (_gate)
        {
            var removedSessions = _subscriptions
                .Where(s => s.Id == instrumentId
                    && s.Type == dataType
                    && (afterHours is null || s.AfterHours == afterHours.Value))
                .Select(s => s.AfterHours)
                .ToList();
            _subscriptions.RemoveWhere(s => s.Id == instrumentId
                && s.Type == dataType
                && (afterHours is null || s.AfterHours == afterHours.Value));
            RefreshBrokerSymbolMappingLocked(brokerSymbol);

            sessionsToRemove = removedSessions
                .Where(sessionFlag => !_subscriptions.Any(other =>
                    other.Type == dataType
                    && other.AfterHours == sessionFlag
                    && string.Equals(
                        FubonInstrumentSymbols.ResolveMarketDataSymbol(_specifications, other.Id) ?? other.Id.Value,
                        brokerSymbol,
                        StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        if (!_connected || dataType is not (MarketDataType.Trade or MarketDataType.Quote))
        {
            return;
        }

        foreach (var sessionFlag in sessionsToRemove)
        {
            await _pool.UnsubscribeAsync(brokerSymbol, dataType, sessionFlag, cancellationToken).ConfigureAwait(false);
        }
    }

    public ValueTask DisposeAsync()
    {
        _connected = false;
        _canonicalByBrokerSymbol.Clear();
        return _pool.DisposeAsync();
    }

    private void HandleMessage(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        try
        {
            foreach (var evt in FubonNeoTradeMessageParser.ParseTradesMessage(message, _specifications, _clock))
            {
                _postIngress(NormalizeCanonicalInstrument(evt));
            }

            foreach (var evt in FubonNeoBooksMessageParser.ParseBooksMessage(message, _specifications, _clock))
            {
                _postIngress(NormalizeCanonicalInstrument(evt));
            }
        }
        catch (JsonException)
        {
            // Ignore malformed JSON frames without crashing the WebSocket receive thread.
        }
    }

    private TradeMarketDataEvent NormalizeCanonicalInstrument(TradeMarketDataEvent evt)
    {
        if (_canonicalByBrokerSymbol.TryGetValue(evt.Trade.InstrumentId.Value, out var canonical)
            && canonical != evt.Trade.InstrumentId)
        {
            return evt with
            {
                Trade = evt.Trade with { InstrumentId = canonical },
            };
        }

        return evt;
    }

    private QuoteMarketDataEvent NormalizeCanonicalInstrument(QuoteMarketDataEvent evt)
    {
        if (_canonicalByBrokerSymbol.TryGetValue(evt.Quote.InstrumentId.Value, out var canonical)
            && canonical != evt.Quote.InstrumentId)
        {
            return evt with
            {
                Quote = evt.Quote with { InstrumentId = canonical },
            };
        }

        return evt;
    }

    private void RefreshBrokerSymbolMappingLocked(string brokerSymbol)
    {
        foreach (var sub in _subscriptions)
        {
            var mapped = FubonInstrumentSymbols.ResolveMarketDataSymbol(_specifications, sub.Id) ?? sub.Id.Value;
            if (string.Equals(mapped, brokerSymbol, StringComparison.OrdinalIgnoreCase))
            {
                _canonicalByBrokerSymbol[brokerSymbol] = sub.Id;
                return;
            }
        }

        _canonicalByBrokerSymbol.TryRemove(brokerSymbol, out _);
    }

    private async Task ResubscribeAllAsync(CancellationToken cancellationToken)
    {
        List<(InstrumentId Id, MarketDataType Type, bool AfterHours)> copy;
        lock (_gate)
        {
            copy = _subscriptions.ToList();
        }

        foreach (var (id, type, afterHours) in copy)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (type is not (MarketDataType.Trade or MarketDataType.Quote))
            {
                continue;
            }

            var brokerSymbol = FubonInstrumentSymbols.ResolveMarketDataSymbol(_specifications, id)
                ?? id.Value;
            _canonicalByBrokerSymbol[brokerSymbol] = id;
            await _pool.SubscribeAsync(brokerSymbol, type, afterHours, cancellationToken).ConfigureAwait(false);
        }
    }
}