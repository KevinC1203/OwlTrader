namespace QuantTrading.Adapters.Fubon;

using QuantTrading.Domain;

public sealed record FubonWebSocketShardHealth(
    int ShardIndex,
    string State,
    int SubscriptionCount,
    int MaxSubscriptions,
    DateTimeOffset? LastMessageUtc,
    int ReconnectCount);

public sealed record FubonWebSocketPoolHealth(
    int ActiveShards,
    int MaxShards,
    int TotalSubscriptions,
    int CapacitySubscriptions,
    IReadOnlyList<FubonWebSocketShardHealth> Shards);

/// <summary>
/// Manages up to <see cref="DefaultMaxShards"/> Fubon futures/options WebSocket connections under a single login,
/// strictly capping each connection at <see cref="DefaultMaxSubscriptionsPerShard"/> (<c>symbol x channel</c>)
/// subscriptions with shard-isolated exponential-backoff reconnect and a liveness watchdog.
/// </summary>
public sealed class FubonNeoWebSocketPool : IAsyncDisposable
{
    public const int DefaultMaxShards = 7;
    public const int DefaultMaxSubscriptionsPerShard = 300;
    public const int DefaultMaxConsecutiveStaleReconnects = 5;
    public static readonly TimeSpan MaxReconnectDelay = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan DefaultStaleThreshold = TimeSpan.FromSeconds(90);
    public static readonly TimeSpan DefaultWatchdogInterval = TimeSpan.FromSeconds(10);

    private readonly Func<IFubonFutOptWebSocketClient> _clientFactory;
    private readonly Action<string> _onMessage;
    private readonly Func<DateTimeOffset> _utcClock;
    private readonly Func<int, TimeSpan> _reconnectDelayProvider;
    private readonly TimeSpan _staleThreshold;
    private readonly TimeSpan _watchdogInterval;
    private readonly int _maxReconnectAttempts;
    private readonly int _maxConsecutiveStaleReconnects;

    private readonly SemaphoreSlim _mutationGate = new(1, 1);
    private readonly object _snapshotLock = new();
    private readonly List<ShardState> _shards = [];
    private readonly Dictionary<SubscriptionKey, ShardState> _subscriptionToShard = new();
    private readonly HashSet<SubscriptionKey> _pendingSubscriptions = new();

    private CancellationTokenSource? _lifetimeCts;
    private Timer? _watchdogTimer;
    private Task? _disposeTask;
    private volatile bool _isConnected;
    private volatile bool _disposed;

    public FubonNeoWebSocketPool(
        Func<IFubonFutOptWebSocketClient> clientFactory,
        Action<string> onMessage,
        int maxSubscriptionsPerShard = DefaultMaxSubscriptionsPerShard,
        int maxShards = DefaultMaxShards,
        Func<DateTimeOffset>? utcClock = null,
        Func<int, TimeSpan>? reconnectDelayProvider = null,
        TimeSpan? staleThreshold = null,
        TimeSpan? watchdogInterval = null,
        int maxReconnectAttempts = 10,
        int maxConsecutiveStaleReconnects = DefaultMaxConsecutiveStaleReconnects)
    {
        ArgumentNullException.ThrowIfNull(clientFactory);
        ArgumentNullException.ThrowIfNull(onMessage);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSubscriptionsPerShard);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxShards);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxReconnectAttempts);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxConsecutiveStaleReconnects);

        _clientFactory = clientFactory;
        _onMessage = onMessage;
        MaxSubscriptionsPerShard = maxSubscriptionsPerShard;
        MaxShards = maxShards;
        _utcClock = utcClock ?? (() => DateTimeOffset.UtcNow);
        _reconnectDelayProvider = reconnectDelayProvider ?? ComputeReconnectDelay;
        _staleThreshold = staleThreshold ?? DefaultStaleThreshold;
        _watchdogInterval = watchdogInterval ?? DefaultWatchdogInterval;
        _maxReconnectAttempts = maxReconnectAttempts;
        _maxConsecutiveStaleReconnects = maxConsecutiveStaleReconnects;
    }

    public int MaxShards { get; }

    public int MaxSubscriptionsPerShard { get; }

    public int CapacitySubscriptions => MaxShards * MaxSubscriptionsPerShard;

    public static TimeSpan ComputeReconnectDelay(int attempt)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(attempt);
        if (attempt >= 6)
        {
            return MaxReconnectDelay;
        }

        var delay = TimeSpan.FromSeconds(1 << (attempt - 1));
        return delay > MaxReconnectDelay ? MaxReconnectDelay : delay;
    }

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _mutationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_isConnected)
            {
                return;
            }

            _lifetimeCts?.Dispose();
            _lifetimeCts = new CancellationTokenSource();
            _isConnected = true;

            try
            {
                await SpawnAndConnectShardLockedAsync(cancellationToken).ConfigureAwait(false);

                List<SubscriptionKey> pending;
                lock (_snapshotLock)
                {
                    pending = [.. _pendingSubscriptions];
                    _pendingSubscriptions.Clear();
                }

                foreach (var key in pending)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await SubscribeLockedAsync(key, cancellationToken).ConfigureAwait(false);
                }

                StartWatchdogLocked();
            }
            catch
            {
                await DisconnectAllShardsLockedAsync(CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _mutationGate.Release();
        }
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            return;
        }

        await _mutationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_disposed)
            {
                return;
            }

            await DisconnectAllShardsLockedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _mutationGate.Release();
        }
    }

    public async Task SubscribeAsync(
        string brokerSymbol,
        MarketDataType dataType,
        bool afterHours,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(brokerSymbol);
        if (dataType is not (MarketDataType.Trade or MarketDataType.Quote))
        {
            throw new NotSupportedException(
                $"Fubon futopt WebSocket pool only supports Trade and Quote subscriptions, not '{dataType}'.");
        }

        var key = new SubscriptionKey(brokerSymbol.Trim(), dataType, afterHours);
        await _mutationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_isConnected)
            {
                lock (_snapshotLock)
                {
                    if (_pendingSubscriptions.Contains(key))
                    {
                        return;
                    }

                    if (_pendingSubscriptions.Count >= CapacitySubscriptions)
                    {
                        throw CreateCapacityExceededException(_pendingSubscriptions.Count, key);
                    }

                    _pendingSubscriptions.Add(key);
                }

                return;
            }

            await SubscribeLockedAsync(key, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _mutationGate.Release();
        }
    }

    public async Task UnsubscribeAsync(
        string brokerSymbol,
        MarketDataType dataType,
        bool afterHours,
        CancellationToken cancellationToken)
    {
        if (_disposed || string.IsNullOrWhiteSpace(brokerSymbol))
        {
            return;
        }

        var key = new SubscriptionKey(brokerSymbol.Trim(), dataType, afterHours);
        await _mutationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_disposed)
            {
                return;
            }

            ShardState? shard;
            lock (_snapshotLock)
            {
                _pendingSubscriptions.Remove(key);
                if (!_subscriptionToShard.TryGetValue(key, out shard))
                {
                    return;
                }

                _subscriptionToShard.Remove(key);
                shard.RemoveSubscription(key);
            }

            if (shard.Client.IsConnected)
            {
                await shard.Client.UnsubscribeAsync(key.BrokerSymbol, key.DataType, key.AfterHours, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            _mutationGate.Release();
        }
    }

    public FubonWebSocketPoolHealth GetHealth()
    {
        lock (_snapshotLock)
        {
            var shardSnapshots = new List<FubonWebSocketShardHealth>(_shards.Count);
            var total = 0;
            foreach (var shard in _shards)
            {
                var health = shard.ToHealth(MaxSubscriptionsPerShard);
                shardSnapshots.Add(health);
                total += health.SubscriptionCount;
            }

            return new FubonWebSocketPoolHealth(
                ActiveShards: _shards.Count,
                MaxShards: MaxShards,
                TotalSubscriptions: total,
                CapacitySubscriptions: CapacitySubscriptions,
                Shards: shardSnapshots);
        }
    }

    /// <summary>
    /// Evaluates shard liveness against <see cref="_staleThreshold"/> and schedules shard-isolated
    /// reconnects for stale connections. Invoked automatically by the background watchdog timer.
    /// </summary>
    public void CheckLiveness()
    {
        if (!_isConnected || _disposed)
        {
            return;
        }

        List<ShardState> snapshot;
        lock (_snapshotLock)
        {
            snapshot = [.. _shards];
        }

        var now = _utcClock();
        foreach (var shard in snapshot)
        {
            if (!string.Equals(shard.State, "Connected", StringComparison.Ordinal))
            {
                continue;
            }

            if (shard.IsReconnecting)
            {
                continue;
            }

            if (now - shard.LastActivityUtc > _staleThreshold)
            {
                if (shard.TryConsumeStaleStrike(_maxConsecutiveStaleReconnects))
                {
                    TriggerShardReconnect(shard, "liveness-watchdog-stale");
                }
                else
                {
                    shard.SetState("Degraded");
                }
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        Task disposeTask;
        lock (_snapshotLock)
        {
            if (_disposeTask is not null)
            {
                return new ValueTask(_disposeTask);
            }

            disposeTask = DisposeCoreAsync();
            _disposeTask = disposeTask;
        }

        return new ValueTask(disposeTask);
    }

    private async Task DisposeCoreAsync()
    {
        await _mutationGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            _disposed = true;
            await DisconnectAllShardsLockedAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            // Intentionally do not dispose _mutationGate: AvailableWaitHandle is never accessed so it holds no
            // OS handle, and keeping it alive prevents concurrent DisconnectAsync/UnsubscribeAsync callers from
            // throwing ObjectDisposedException when releasing the semaphore after DisposeAsync completes.
            _mutationGate.Release();
        }
    }

    private async Task SubscribeLockedAsync(SubscriptionKey key, CancellationToken cancellationToken)
    {
        ShardState? targetShard = null;
        var totalAssigned = 0;
        var activeShards = 0;

        lock (_snapshotLock)
        {
            if (_subscriptionToShard.ContainsKey(key))
            {
                return;
            }

            totalAssigned = _subscriptionToShard.Count;
            activeShards = _shards.Count;

            if (totalAssigned >= CapacitySubscriptions)
            {
                throw CreateCapacityExceededException(totalAssigned, key);
            }

            // Prefer the least-loaded Connected shard strictly under MaxSubscriptionsPerShard.
            foreach (var shard in _shards)
            {
                if (!string.Equals(shard.State, "Connected", StringComparison.Ordinal))
                {
                    continue;
                }

                var count = shard.SubscriptionCount;
                if (count < MaxSubscriptionsPerShard
                    && (targetShard is null || count < targetShard.SubscriptionCount))
                {
                    targetShard = shard;
                }
            }

            // Fall back to any non-Faulted shard with capacity if no Connected shard has room and we cannot spawn more.
            if (targetShard is null && activeShards >= MaxShards)
            {
                foreach (var shard in _shards)
                {
                    if (string.Equals(shard.State, "Faulted", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var count = shard.SubscriptionCount;
                    if (count < MaxSubscriptionsPerShard
                        && (targetShard is null || count < targetShard.SubscriptionCount))
                    {
                        targetShard = shard;
                    }
                }
            }
        }

        if (targetShard is null)
        {
            if (activeShards >= MaxShards)
            {
                throw CreateCapacityExceededException(totalAssigned, key);
            }

            targetShard = await SpawnAndConnectShardLockedAsync(cancellationToken).ConfigureAwait(false);
        }

        bool sendImmediately;
        lock (_snapshotLock)
        {
            targetShard.AddSubscription(key);
            _subscriptionToShard[key] = targetShard;
            sendImmediately = !targetShard.IsReconnecting
                && targetShard.Client.IsConnected
                && targetShard.State is "Connected" or "Degraded";
        }

        if (!sendImmediately)
        {
            return;
        }

        try
        {
            await targetShard.Client.SubscribeAsync(key.BrokerSymbol, key.DataType, key.AfterHours, cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            lock (_snapshotLock)
            {
                targetShard.RemoveSubscription(key);
                _subscriptionToShard.Remove(key);
            }

            throw;
        }
    }

    private async Task<ShardState> SpawnAndConnectShardLockedAsync(CancellationToken cancellationToken)
    {
        var shardIndex = _shards.Count;
        var client = _clientFactory()
            ?? throw new InvalidOperationException("Fubon WebSocket client factory returned null.");
        var shard = new ShardState(shardIndex, client, _utcClock());

        client.OnMessage = message => HandleShardMessage(shard, message);
        client.OnDisconnected = reason => HandleShardDisconnected(shard, reason);
        client.OnError = _ => { };

        try
        {
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            shard.SetIntentionalDisconnect(true);
            client.OnMessage = null;
            client.OnDisconnected = null;
            client.OnError = null;
            try
            {
                await client.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // Best-effort cleanup of half-open socket.
            }

            throw;
        }

        shard.MarkConnected(_utcClock());

        lock (_snapshotLock)
        {
            _shards.Add(shard);
        }

        return shard;
    }

    private async Task DisconnectAllShardsLockedAsync(CancellationToken cancellationToken)
    {
        _isConnected = false;

        _watchdogTimer?.Dispose();
        _watchdogTimer = null;

        CancellationTokenSource? cts;
        lock (_snapshotLock)
        {
            cts = _lifetimeCts;
            _lifetimeCts = null;
        }

        if (cts is not null)
        {
            try
            {
                await cts.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                // Ignore if already disposed.
            }

            cts.Dispose();
        }

        List<ShardState> shardsToDisconnect;
        lock (_snapshotLock)
        {
            shardsToDisconnect = [.. _shards];
            _shards.Clear();
            _subscriptionToShard.Clear();
            _pendingSubscriptions.Clear();
        }

        foreach (var shard in shardsToDisconnect)
        {
            shard.SetIntentionalDisconnect(true);
            shard.Client.OnMessage = null;
            shard.Client.OnDisconnected = null;
            shard.Client.OnError = null;
            shard.SetState("Disconnected");
            try
            {
                await shard.Client.DisconnectAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Continue disconnecting all remaining retained shards to avoid orphaned connections.
            }
        }
    }

    private void StartWatchdogLocked()
    {
        _watchdogTimer?.Dispose();
        _watchdogTimer = null;
        if (_watchdogInterval == Timeout.InfiniteTimeSpan || _watchdogInterval <= TimeSpan.Zero)
        {
            return;
        }

        _watchdogTimer = new Timer(
            static state => ((FubonNeoWebSocketPool)state!).CheckLiveness(),
            this,
            _watchdogInterval,
            _watchdogInterval);
    }

    private void HandleShardMessage(ShardState shard, string message)
    {
        // Single-writer ADR-002 discipline: never block SDK callback on pool locks; record timestamp and forward only.
        shard.RecordMessage(_utcClock());
        _onMessage(message);
    }

    private void HandleShardDisconnected(ShardState shard, string reason)
    {
        if (!_isConnected || _disposed || shard.IsIntentionalDisconnect || shard.IsReconnecting)
        {
            return;
        }

        shard.SetState("Disconnected");
        TriggerShardReconnect(shard, reason);
    }

    private void TriggerShardReconnect(ShardState shard, string reason)
    {
        _ = reason;
        CancellationToken token;
        lock (_snapshotLock)
        {
            if (!_isConnected || _disposed || _lifetimeCts is null || _lifetimeCts.IsCancellationRequested)
            {
                return;
            }

            token = _lifetimeCts.Token;
        }

        if (!shard.TryBeginReconnect())
        {
            return;
        }

        _ = Task.Run(() => ReconnectShardLoopAsync(shard, token), CancellationToken.None);
    }

    private async Task ReconnectShardLoopAsync(ShardState shard, CancellationToken cancellationToken)
    {
        var reconnectEnded = false;
        try
        {
            for (var attempt = 1; attempt <= _maxReconnectAttempts; attempt++)
            {
                if (cancellationToken.IsCancellationRequested || !_isConnected || _disposed)
                {
                    return;
                }

                shard.SetState("Reconnecting");
                var delay = _reconnectDelayProvider(attempt);
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                }

                if (cancellationToken.IsCancellationRequested || !_isConnected || _disposed)
                {
                    return;
                }

                try
                {
                    shard.SetIntentionalDisconnect(true);
                    try
                    {
                        await shard.Client.DisconnectAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch
                    {
                        // Best-effort reset prior to ConnectAsync per Fubon WebSocket lifecycle guide.
                    }
                    finally
                    {
                        shard.SetIntentionalDisconnect(false);
                    }

                    await shard.Client.ConnectAsync(cancellationToken).ConfigureAwait(false);

                    if (cancellationToken.IsCancellationRequested || !_isConnected || _disposed)
                    {
                        await DisconnectQuietlyAsync(shard).ConfigureAwait(false);
                        return;
                    }

                    // Resubscribe ONLY the subscriptions assigned to this shard, looping until any keys
                    // assigned concurrently during reconnect are also subscribed prior to marking Connected.
                    var subscribedOnConn = new HashSet<SubscriptionKey>();
                    while (true)
                    {
                        List<SubscriptionKey> remaining;
                        lock (_snapshotLock)
                        {
                            if (cancellationToken.IsCancellationRequested || !_isConnected || _disposed)
                            {
                                break;
                            }

                            remaining = shard.GetSubscriptionKeysSnapshot()
                                .Where(k => !subscribedOnConn.Contains(k))
                                .ToList();
                            if (remaining.Count == 0)
                            {
                                shard.MarkReconnected(_utcClock());
                                shard.EndReconnect();
                                reconnectEnded = true;
                                return;
                            }
                        }

                        foreach (var key in remaining)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            await shard.Client.SubscribeAsync(key.BrokerSymbol, key.DataType, key.AfterHours, cancellationToken)
                                .ConfigureAwait(false);
                            subscribedOnConn.Add(key);
                        }
                    }

                    await DisconnectQuietlyAsync(shard).ConfigureAwait(false);
                    return;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    if (shard.Client.IsConnected)
                    {
                        await DisconnectQuietlyAsync(shard).ConfigureAwait(false);
                    }

                    return;
                }
                catch
                {
                    // Retry with exponential backoff up to _maxReconnectAttempts.
                }
            }

            shard.SetState("Faulted");
        }
        catch (OperationCanceledException)
        {
            if (shard.Client.IsConnected && (cancellationToken.IsCancellationRequested || !_isConnected || _disposed))
            {
                await DisconnectQuietlyAsync(shard).ConfigureAwait(false);
            }
        }
        finally
        {
            if (!reconnectEnded)
            {
                shard.EndReconnect();
            }

            if (_isConnected
                && !_disposed
                && !cancellationToken.IsCancellationRequested
                && !shard.Client.IsConnected
                && !string.Equals(shard.State, "Faulted", StringComparison.Ordinal))
            {
                TriggerShardReconnect(shard, "post-reconnect-disconnect");
            }
        }
    }

    private static async Task DisconnectQuietlyAsync(ShardState shard)
    {
        shard.SetIntentionalDisconnect(true);
        try
        {
            await shard.Client.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // Best-effort cleanup so no orphaned WebSocket consumes Fubon's 7-connection quota.
        }
    }

    private InvalidOperationException CreateCapacityExceededException(int currentCount, SubscriptionKey key) =>
        new(
            $"Fubon WebSocket pool capacity exceeded: {currentCount}/{CapacitySubscriptions} subscriptions " +
            $"across {MaxShards} shards (max {MaxSubscriptionsPerShard} per shard). " +
            $"Cannot subscribe to '{key.BrokerSymbol}' ({key.DataType}, afterHours={key.AfterHours}).");

    private readonly record struct SubscriptionKey(string BrokerSymbol, MarketDataType DataType, bool AfterHours);

    private sealed class ShardState
    {
        private readonly object _gate = new();
        private readonly HashSet<SubscriptionKey> _subscriptions = new();
        private string _state = "Connecting";
        private long _lastMessageUtcTicks = long.MinValue;
        private long _lastActivityUtcTicks;
        private int _reconnectCount;
        private int _reconnecting;
        private int _intentionalDisconnect;
        private int _consecutiveStaleStrikes;

        public ShardState(int shardIndex, IFubonFutOptWebSocketClient client, DateTimeOffset createdUtc)
        {
            ShardIndex = shardIndex;
            Client = client;
            _lastActivityUtcTicks = createdUtc.UtcTicks;
        }

        public int ShardIndex { get; }

        public IFubonFutOptWebSocketClient Client { get; }

        public string State => Volatile.Read(ref _state);

        public bool IsReconnecting => Volatile.Read(ref _reconnecting) == 1;

        public bool IsIntentionalDisconnect => Volatile.Read(ref _intentionalDisconnect) == 1;

        public DateTimeOffset LastActivityUtc => new(Interlocked.Read(ref _lastActivityUtcTicks), TimeSpan.Zero);

        public int SubscriptionCount
        {
            get
            {
                lock (_gate)
                {
                    return _subscriptions.Count;
                }
            }
        }

        public void SetState(string state) => Volatile.Write(ref _state, state);

        public void SetIntentionalDisconnect(bool value) => Interlocked.Exchange(ref _intentionalDisconnect, value ? 1 : 0);

        public bool TryBeginReconnect() => Interlocked.CompareExchange(ref _reconnecting, 1, 0) == 0;

        public void EndReconnect() => Interlocked.Exchange(ref _reconnecting, 0);

        public bool TryConsumeStaleStrike(int maxConsecutiveStrikes)
        {
            var strikes = Interlocked.Increment(ref _consecutiveStaleStrikes);
            return strikes <= maxConsecutiveStrikes;
        }

        public void MarkConnected(DateTimeOffset nowUtc)
        {
            Interlocked.Exchange(ref _lastActivityUtcTicks, nowUtc.UtcTicks);
            Volatile.Write(ref _state, "Connected");
        }

        public void MarkReconnected(DateTimeOffset nowUtc)
        {
            Interlocked.Increment(ref _reconnectCount);
            Interlocked.Exchange(ref _lastActivityUtcTicks, nowUtc.UtcTicks);
            Volatile.Write(ref _state, "Connected");
        }

        public void RecordMessage(DateTimeOffset nowUtc)
        {
            var ticks = nowUtc.UtcTicks;
            Interlocked.Exchange(ref _lastMessageUtcTicks, ticks);
            Interlocked.Exchange(ref _lastActivityUtcTicks, ticks);
            Interlocked.Exchange(ref _consecutiveStaleStrikes, 0);
            Interlocked.CompareExchange(ref _state, "Connected", "Degraded");
        }

        public void AddSubscription(SubscriptionKey key)
        {
            lock (_gate)
            {
                _subscriptions.Add(key);
            }
        }

        public void RemoveSubscription(SubscriptionKey key)
        {
            lock (_gate)
            {
                _subscriptions.Remove(key);
            }
        }

        public List<SubscriptionKey> GetSubscriptionKeysSnapshot()
        {
            lock (_gate)
            {
                return [.. _subscriptions];
            }
        }

        public FubonWebSocketShardHealth ToHealth(int maxSubscriptions)
        {
            var lastMsgTicks = Interlocked.Read(ref _lastMessageUtcTicks);
            DateTimeOffset? lastMessageUtc = lastMsgTicks == long.MinValue
                ? null
                : new DateTimeOffset(lastMsgTicks, TimeSpan.Zero);

            return new FubonWebSocketShardHealth(
                ShardIndex: ShardIndex,
                State: State,
                SubscriptionCount: SubscriptionCount,
                MaxSubscriptions: maxSubscriptions,
                LastMessageUtc: lastMessageUtc,
                ReconnectCount: Volatile.Read(ref _reconnectCount));
        }
    }
}
