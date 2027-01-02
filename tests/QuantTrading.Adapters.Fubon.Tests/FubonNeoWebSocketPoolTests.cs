namespace QuantTrading.Adapters.Fubon.Tests;

using System.Collections.Concurrent;
using QuantTrading.Domain;

public sealed class FubonNeoWebSocketPoolTests
{
    [Fact]
    public async Task REQ014_AC04_Pool_ShardsAcrossMultipleConnections_StrictlyUnder300PerShard()
    {
        var factory = new FakeWsClientFactory();
        await using var pool = new FubonNeoWebSocketPool(factory.Create, _ => { }, maxSubscriptionsPerShard: 300, maxShards: 7);
        await pool.ConnectAsync(CancellationToken.None);

        // 400 symbols x 2 channels = 800 subscriptions -> must open exactly 3 shards (300, 300, 200)
        for (var i = 0; i < 400; i++)
        {
            await pool.SubscribeAsync($"SP{i:D4}", MarketDataType.Quote, afterHours: false, CancellationToken.None);
            await pool.SubscribeAsync($"SP{i:D4}", MarketDataType.Trade, afterHours: false, CancellationToken.None);
        }

        var health = pool.GetHealth();
        Assert.Equal(3, health.ActiveShards);
        Assert.Equal(7, health.MaxShards);
        Assert.Equal(800, health.TotalSubscriptions);
        Assert.Equal(2100, health.CapacitySubscriptions);
        Assert.All(health.Shards, s => Assert.InRange(s.SubscriptionCount, 1, 300));
        Assert.Equal([300, 300, 200], health.Shards.Select(s => s.SubscriptionCount).ToArray());
        Assert.Equal(3, factory.Clients.Count);
    }

    [Fact]
    public async Task REQ014_AC04_Pool_RejectsOverflowAboveMaxCapacity_AndBacksOffOnReconnect()
    {
        var factory = new FakeWsClientFactory();
        await using var pool = new FubonNeoWebSocketPool(factory.Create, _ => { }, maxSubscriptionsPerShard: 2, maxShards: 2);
        await pool.ConnectAsync(CancellationToken.None);
        for (var i = 0; i < 4; i++)
        {
            await pool.SubscribeAsync($"S{i}", MarketDataType.Quote, false, CancellationToken.None);
        }

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            pool.SubscribeAsync("S4", MarketDataType.Quote, false, CancellationToken.None));
        Assert.Contains("4/4", ex.Message, StringComparison.Ordinal);

        // Verify reconnect backoff sequence: 1s, 2s, 4s, 8s, 16s, 30s, capped <= 30s
        Assert.Equal(TimeSpan.FromSeconds(1), FubonNeoWebSocketPool.ComputeReconnectDelay(1));
        Assert.Equal(TimeSpan.FromSeconds(2), FubonNeoWebSocketPool.ComputeReconnectDelay(2));
        Assert.Equal(TimeSpan.FromSeconds(4), FubonNeoWebSocketPool.ComputeReconnectDelay(3));
        Assert.Equal(TimeSpan.FromSeconds(8), FubonNeoWebSocketPool.ComputeReconnectDelay(4));
        Assert.Equal(TimeSpan.FromSeconds(16), FubonNeoWebSocketPool.ComputeReconnectDelay(5));
        Assert.Equal(TimeSpan.FromSeconds(30), FubonNeoWebSocketPool.ComputeReconnectDelay(6));
        Assert.Equal(TimeSpan.FromSeconds(30), FubonNeoWebSocketPool.ComputeReconnectDelay(10));
    }

    [Fact]
    public async Task REQ014_AC04_Pool_DeduplicatesIdenticalSubscriptions()
    {
        var factory = new FakeWsClientFactory();
        await using var pool = new FubonNeoWebSocketPool(factory.Create, _ => { });
        await pool.ConnectAsync(CancellationToken.None);
        await pool.SubscribeAsync("TXFG6/H6", MarketDataType.Quote, false, CancellationToken.None);
        await pool.SubscribeAsync("TXFG6/H6", MarketDataType.Quote, false, CancellationToken.None);

        Assert.Equal(1, pool.GetHealth().TotalSubscriptions);
        Assert.Single(factory.Clients[0].SubscribeHistory);

        // Day vs night session (afterHours) are distinct Fubon subscriptions
        await pool.SubscribeAsync("TXFG6/H6", MarketDataType.Quote, true, CancellationToken.None);
        Assert.Equal(2, pool.GetHealth().TotalSubscriptions);
        Assert.Equal(2, factory.Clients[0].SubscribeHistory.Count);
    }

    [Fact]
    public async Task REQ014_AC04_Pool_UnsubscribeFreesCapacity_AndAllowsSubsequentSubscribe()
    {
        var factory = new FakeWsClientFactory();
        await using var pool = new FubonNeoWebSocketPool(factory.Create, _ => { }, maxSubscriptionsPerShard: 2, maxShards: 2);
        await pool.ConnectAsync(CancellationToken.None);
        for (var i = 0; i < 4; i++)
        {
            await pool.SubscribeAsync($"S{i}", MarketDataType.Quote, false, CancellationToken.None);
        }

        await pool.UnsubscribeAsync("S1", MarketDataType.Quote, false, CancellationToken.None);

        var healthAfterUnsub = pool.GetHealth();
        Assert.Equal(3, healthAfterUnsub.TotalSubscriptions);
        Assert.Equal(1, healthAfterUnsub.Shards[0].SubscriptionCount);
        Assert.Equal(2, healthAfterUnsub.Shards[1].SubscriptionCount);
        Assert.Contains(("S1", MarketDataType.Quote, false), factory.Clients[0].UnsubscribeHistory);

        // Now subscribing a new symbol must succeed and land on the least-loaded shard (shard 0)
        await pool.SubscribeAsync("S4", MarketDataType.Quote, false, CancellationToken.None);
        var healthAfterResub = pool.GetHealth();
        Assert.Equal(4, healthAfterResub.TotalSubscriptions);
        Assert.Equal(2, healthAfterResub.Shards[0].SubscriptionCount);
        Assert.Contains(("S4", MarketDataType.Quote, false), factory.Clients[0].SubscribeHistory);
    }

    [Fact]
    public async Task REQ014_AC04_Pool_ShardIsolatedReconnect_ResubscribesOnlyDisconnectedShardKeys()
    {
        var factory = new FakeWsClientFactory();
        var observedAttempts = new ConcurrentQueue<int>();
        await using var pool = new FubonNeoWebSocketPool(
            factory.Create,
            _ => { },
            maxSubscriptionsPerShard: 2,
            maxShards: 2,
            reconnectDelayProvider: attempt =>
            {
                observedAttempts.Enqueue(attempt);
                return TimeSpan.FromMilliseconds(5);
            },
            watchdogInterval: Timeout.InfiniteTimeSpan);
        await pool.ConnectAsync(CancellationToken.None);

        await pool.SubscribeAsync("S0", MarketDataType.Quote, false, CancellationToken.None);
        await pool.SubscribeAsync("S1", MarketDataType.Trade, false, CancellationToken.None);
        await pool.SubscribeAsync("S2", MarketDataType.Quote, false, CancellationToken.None);
        await pool.SubscribeAsync("S3", MarketDataType.Trade, true, CancellationToken.None);

        var shard0Client = factory.Clients[0];
        var shard1Client = factory.Clients[1];
        shard0Client.SubscribeHistory.Clear();
        shard1Client.SubscribeHistory.Clear();

        // Fail first reconnect attempt, succeed on second to verify backoff progression
        shard0Client.FailNextConnectCount = 1;
        shard0Client.SimulateUnexpectedDisconnect("server-going-away-1001");

        await WaitUntilAsync(() => pool.GetHealth().Shards[0].ReconnectCount == 1 && pool.GetHealth().Shards[0].State == "Connected");

        var health = pool.GetHealth();
        Assert.Equal(2, health.ActiveShards);
        Assert.Equal("Connected", health.Shards[0].State);
        Assert.Equal(1, health.Shards[0].ReconnectCount);
        Assert.Equal("Connected", health.Shards[1].State);
        Assert.Equal(0, health.Shards[1].ReconnectCount);

        // Verify backoff attempts were 1 then 2
        Assert.Equal([1, 2], observedAttempts.ToArray());

        // Shard 0 resubscribed ONLY its own keys
        Assert.Equal(2, shard0Client.SubscribeHistory.Count);
        Assert.Contains(("S0", MarketDataType.Quote, false), shard0Client.SubscribeHistory);
        Assert.Contains(("S1", MarketDataType.Trade, false), shard0Client.SubscribeHistory);

        // Shard 1 was completely unaffected
        Assert.Empty(shard1Client.SubscribeHistory);
        Assert.Equal(1, shard1Client.ConnectCount);
        Assert.Equal(0, shard1Client.DisconnectCount);
    }

    [Fact]
    public async Task REQ014_AC04_Pool_TracksLastMessageUtc_AndForwardsMessagesToCallback()
    {
        var factory = new FakeWsClientFactory();
        var now = new DateTimeOffset(2027, 1, 1, 9, 0, 0, TimeSpan.Zero);
        var received = new ConcurrentQueue<string>();
        await using var pool = new FubonNeoWebSocketPool(
            factory.Create,
            msg => received.Enqueue(msg),
            maxSubscriptionsPerShard: 1,
            maxShards: 2,
            utcClock: () => now,
            watchdogInterval: Timeout.InfiniteTimeSpan);
        await pool.ConnectAsync(CancellationToken.None);
        await pool.SubscribeAsync("S0", MarketDataType.Quote, false, CancellationToken.None);
        await pool.SubscribeAsync("S1", MarketDataType.Quote, false, CancellationToken.None);

        Assert.Null(pool.GetHealth().Shards[0].LastMessageUtc);
        Assert.Null(pool.GetHealth().Shards[1].LastMessageUtc);

        now = now.AddSeconds(12);
        factory.Clients[0].EmitMessage("{\"event\":\"heartbeat\"}");

        Assert.True(received.TryDequeue(out var msg));
        Assert.Equal("{\"event\":\"heartbeat\"}", msg);
        var health = pool.GetHealth();
        Assert.Equal(now, health.Shards[0].LastMessageUtc);
        Assert.Null(health.Shards[1].LastMessageUtc);
    }

    [Fact]
    public async Task REQ014_AC04_Pool_DisconnectAndDispose_CleanlyDisconnectsAllRetainedShards()
    {
        var factory = new FakeWsClientFactory();
        var pool = new FubonNeoWebSocketPool(
            factory.Create,
            _ => { },
            maxSubscriptionsPerShard: 1,
            maxShards: 4,
            reconnectDelayProvider: _ => TimeSpan.FromMilliseconds(5),
            watchdogInterval: Timeout.InfiniteTimeSpan);
        await pool.ConnectAsync(CancellationToken.None);
        await pool.SubscribeAsync("S0", MarketDataType.Quote, false, CancellationToken.None);
        await pool.SubscribeAsync("S1", MarketDataType.Quote, false, CancellationToken.None);
        await pool.SubscribeAsync("S2", MarketDataType.Quote, false, CancellationToken.None);

        Assert.Equal(3, factory.Clients.Count);

        await pool.DisposeAsync();

        Assert.All(factory.Clients, c =>
        {
            Assert.False(c.IsConnected);
            Assert.Equal(1, c.DisconnectCount);
        });
        Assert.Equal(0, pool.GetHealth().ActiveShards);
        Assert.Equal(0, pool.GetHealth().TotalSubscriptions);
    }

    [Fact]
    public async Task REQ014_AC04_Pool_WatchdogTriggersReconnect_WhenShardIsStale()
    {
        var factory = new FakeWsClientFactory();
        var now = new DateTimeOffset(2027, 1, 1, 9, 0, 0, TimeSpan.Zero);
        await using var pool = new FubonNeoWebSocketPool(
            factory.Create,
            _ => { },
            maxSubscriptionsPerShard: 1,
            maxShards: 2,
            utcClock: () => now,
            reconnectDelayProvider: _ => TimeSpan.FromMilliseconds(5),
            staleThreshold: TimeSpan.FromSeconds(90),
            watchdogInterval: Timeout.InfiniteTimeSpan);
        await pool.ConnectAsync(CancellationToken.None);
        await pool.SubscribeAsync("S0", MarketDataType.Quote, false, CancellationToken.None);
        await pool.SubscribeAsync("S1", MarketDataType.Quote, false, CancellationToken.None);

        factory.Clients[0].SubscribeHistory.Clear();
        factory.Clients[1].SubscribeHistory.Clear();

        // Advance time 60s and deliver a message only to shard 1
        now = now.AddSeconds(60);
        factory.Clients[1].EmitMessage("{\"event\":\"heartbeat\"}");

        // Advance another 40s (shard 0 is 100s stale > 90s; shard 1 is 40s < 90s)
        now = now.AddSeconds(40);
        pool.CheckLiveness();

        await WaitUntilAsync(() => pool.GetHealth().Shards[0].ReconnectCount == 1 && pool.GetHealth().Shards[0].State == "Connected");

        Assert.Equal(1, pool.GetHealth().Shards[0].ReconnectCount);
        Assert.Equal(0, pool.GetHealth().Shards[1].ReconnectCount);
        Assert.Single(factory.Clients[0].SubscribeHistory);
        Assert.Empty(factory.Clients[1].SubscribeHistory);
    }

    [Fact]
    public async Task REQ014_AC04_MarketDataClient_DelegatesToPool_ExposesPoolHealth_AndNormalizesToIngress()
    {
        var factory = new FakeWsClientFactory();
        var ingressEvents = new List<MarketDataEvent>();
        await using var client = new FubonNeoMarketDataClient(
            factory.Create,
            evt => ingressEvents.Add(evt),
            clock: () => new UtcNanoseconds(1_700_000_000_000_000_000L));

        await client.ConnectAsync(CancellationToken.None);
        await client.SubscribeAsync(new InstrumentId("TXFG6/H6"), MarketDataType.Quote, CancellationToken.None);
        await client.SubscribeAsync(new InstrumentId("TXFG6/H6"), MarketDataType.Trade, CancellationToken.None);

        var health = client.GetPoolHealth();
        Assert.Equal(1, health.ActiveShards);
        Assert.Equal(2, health.TotalSubscriptions);
        Assert.Equal(2100, health.CapacitySubscriptions);

        const string booksJson = """
            {
              "data": {
                "symbol": "TXFG6/H6",
                "bids": [ { "price": -12, "size": 5 } ],
                "asks": [ { "price": -10, "size": 4 } ]
              }
            }
            """;
        factory.Clients[0].EmitMessage(booksJson);

        var quoteEvt = Assert.IsType<QuoteMarketDataEvent>(Assert.Single(ingressEvents));
        Assert.Equal("TXFG6/H6", quoteEvt.Quote.InstrumentId.Value);
        Assert.Equal(-12m, quoteEvt.Quote.BidPrice.Value);
        Assert.Equal(-10m, quoteEvt.Quote.AskPrice.Value);
    }

    [Fact]
    public async Task REQ014_AC04_MarketDataClient_CalendarSpread_SubscribesUniqueTaifexSpreadSymbolsAndNormalizesInboundToCanonical()
    {
        var instrumentsPath = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "config", "instruments.taifex.json"));
        var specs = QuantTrading.TradingCalendar.TaifexInstrumentSpecificationSource.LoadFromFile(instrumentsPath);

        var txSpread1 = new InstrumentId("TX-202701/202702");
        var txSpread2 = new InstrumentId("TX-202701/202703");
        var mxSpread = new InstrumentId("MX-202701/202702");

        Assert.Equal("TXFA7/B7", FubonInstrumentSymbols.ResolveMarketDataSymbol(specs, txSpread1));
        Assert.Equal("TXFA7/C7", FubonInstrumentSymbols.ResolveMarketDataSymbol(specs, txSpread2));
        Assert.Equal("MXFA7/B7", FubonInstrumentSymbols.ResolveMarketDataSymbol(specs, mxSpread));

        var factory = new FakeWsClientFactory();
        var ingressEvents = new List<MarketDataEvent>();
        await using var client = new FubonNeoMarketDataClient(
            factory.Create,
            evt => ingressEvents.Add(evt),
            clock: () => new UtcNanoseconds(1_700_000_000_000_000_000L),
            specifications: specs);

        await client.ConnectAsync(CancellationToken.None);
        await client.SubscribeAsync(txSpread1, MarketDataType.Quote, CancellationToken.None);
        await client.SubscribeAsync(txSpread1, MarketDataType.Trade, CancellationToken.None);
        await client.SubscribeAsync(txSpread2, MarketDataType.Quote, CancellationToken.None);
        await client.SubscribeAsync(mxSpread, MarketDataType.Quote, CancellationToken.None);

        var wireSubs = factory.Clients[0].SubscribeHistory.ToArray();
        Assert.Contains(wireSubs, s => s.Symbol == "TXFA7/B7" && s.Type == MarketDataType.Quote);
        Assert.Contains(wireSubs, s => s.Symbol == "TXFA7/B7" && s.Type == MarketDataType.Trade);
        Assert.Contains(wireSubs, s => s.Symbol == "TXFA7/C7" && s.Type == MarketDataType.Quote);
        Assert.Contains(wireSubs, s => s.Symbol == "MXFA7/B7" && s.Type == MarketDataType.Quote);
        Assert.DoesNotContain(wireSubs, s => s.Symbol == "TXF");

        var providerHealth = ((QuantTrading.Abstractions.IMarketDataPoolHealthProvider)client).GetMarketDataPoolHealth();
        Assert.Equal(1, providerHealth.ActiveShards);
        Assert.Equal(4, providerHealth.TotalSubscriptions);

        const string txBooksJson = """
            {
              "data": {
                "symbol": "TXFA7/B7",
                "bids": [ { "price": -15, "size": 6 } ],
                "asks": [ { "price": -14, "size": 4 } ]
              }
            }
            """;
        const string txTradesJson = """
            {
              "data": {
                "symbol": "TXFA7/B7",
                "serial": 101,
                "trades": [ { "price": -14, "size": 2 } ]
              }
            }
            """;
        const string mxBooksJson = """
            {
              "data": {
                "symbol": "MXFA7/B7",
                "bids": [ { "price": -8, "size": 3 } ],
                "asks": [ { "price": -7, "size": 5 } ]
              }
            }
            """;

        factory.Clients[0].EmitMessage(txBooksJson);
        factory.Clients[0].EmitMessage(txTradesJson);
        factory.Clients[0].EmitMessage(mxBooksJson);

        Assert.Equal(3, ingressEvents.Count);
        var txQuote = Assert.IsType<QuoteMarketDataEvent>(ingressEvents[0]);
        Assert.Equal(txSpread1, txQuote.Quote.InstrumentId);
        Assert.Equal(-15m, txQuote.Quote.BidPrice.Value);

        var txTrade = Assert.IsType<TradeMarketDataEvent>(ingressEvents[1]);
        Assert.Equal(txSpread1, txTrade.Trade.InstrumentId);
        Assert.Equal(-14m, txTrade.Trade.Price.Value);

        var mxQuote = Assert.IsType<QuoteMarketDataEvent>(ingressEvents[2]);
        Assert.Equal(mxSpread, mxQuote.Quote.InstrumentId);

        // Unsubscribing Trade keeps Quote canonical mapping active
        await client.UnsubscribeAsync(txSpread1, MarketDataType.Trade, CancellationToken.None);
        ingressEvents.Clear();
        factory.Clients[0].EmitMessage(txBooksJson);
        Assert.Equal(txSpread1, Assert.IsType<QuoteMarketDataEvent>(Assert.Single(ingressEvents)).Quote.InstrumentId);

        // Unsubscribing Quote removes the wire subscription and canonical mapping
        await client.UnsubscribeAsync(txSpread1, MarketDataType.Quote, CancellationToken.None);
        Assert.Contains(factory.Clients[0].UnsubscribeHistory, u => u.Symbol == "TXFA7/B7" && u.Type == MarketDataType.Quote);
        ingressEvents.Clear();
        factory.Clients[0].EmitMessage(txBooksJson);
        Assert.Equal(new InstrumentId("TXFA7/B7"), Assert.IsType<QuoteMarketDataEvent>(Assert.Single(ingressEvents)).Quote.InstrumentId);
    }

    [Fact]
    public async Task REQ014_AC04_Pool_DisconnectCallbackReturnsImmediately_ReconnectRunsOffCallbackThread()
    {
        var factory = new FakeWsClientFactory();
        var connectGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var pool = new FubonNeoWebSocketPool(
            factory.Create,
            _ => { },
            maxSubscriptionsPerShard: 2,
            maxShards: 2,
            reconnectDelayProvider: _ => TimeSpan.FromMilliseconds(5),
            watchdogInterval: Timeout.InfiniteTimeSpan);
        await pool.ConnectAsync(CancellationToken.None);
        await pool.SubscribeAsync("S0", MarketDataType.Quote, false, CancellationToken.None);

        var shard0 = factory.Clients[0];
        shard0.ConnectGate = connectGate.Task;

        // Simulating disconnect must return immediately without blocking on ConnectGate or backoff delay.
        var sw = System.Diagnostics.Stopwatch.StartNew();
        shard0.SimulateUnexpectedDisconnect("network-reset");
        sw.Stop();

        Assert.True(sw.Elapsed < TimeSpan.FromMilliseconds(250), $"OnDisconnected blocked for {sw.Elapsed}.");
        await WaitUntilAsync(() => pool.GetHealth().Shards[0].State == "Reconnecting");

        connectGate.SetResult();
        await WaitUntilAsync(() => pool.GetHealth().Shards[0].State == "Connected" && pool.GetHealth().Shards[0].ReconnectCount == 1);
    }

    [Fact]
    public async Task REQ014_AC04_Pool_ExhaustedReconnectAttempts_TransitionsShardToFaulted_WithoutAffectingOtherShards()
    {
        var factory = new FakeWsClientFactory();
        await using var pool = new FubonNeoWebSocketPool(
            factory.Create,
            _ => { },
            maxSubscriptionsPerShard: 1,
            maxShards: 2,
            reconnectDelayProvider: _ => TimeSpan.FromMilliseconds(2),
            watchdogInterval: Timeout.InfiniteTimeSpan,
            maxReconnectAttempts: 3);
        await pool.ConnectAsync(CancellationToken.None);
        await pool.SubscribeAsync("S0", MarketDataType.Quote, false, CancellationToken.None);
        await pool.SubscribeAsync("S1", MarketDataType.Quote, false, CancellationToken.None);

        factory.Clients[0].FailNextConnectCount = 10;
        factory.Clients[0].SimulateUnexpectedDisconnect("fatal-502");

        await WaitUntilAsync(() => pool.GetHealth().Shards[0].State == "Faulted");

        var health = pool.GetHealth();
        Assert.Equal("Faulted", health.Shards[0].State);
        Assert.Equal(0, health.Shards[0].ReconnectCount);
        Assert.Equal(4, factory.Clients[0].ConnectCount); // 1 initial + 3 failed attempts
        Assert.Equal("Connected", health.Shards[1].State);
        Assert.Equal(1, factory.Clients[1].ConnectCount);
    }

    [Fact]
    public async Task REQ014_AC04_Pool_WatchdogCapsConsecutiveStaleReconnects_TransitionsToDegradedAndRecoversOnMessage()
    {
        var factory = new FakeWsClientFactory();
        var now = new DateTimeOffset(2027, 1, 1, 9, 0, 0, TimeSpan.Zero);
        await using var pool = new FubonNeoWebSocketPool(
            factory.Create,
            _ => { },
            maxSubscriptionsPerShard: 2,
            maxShards: 1,
            utcClock: () => now,
            reconnectDelayProvider: _ => TimeSpan.FromMilliseconds(2),
            staleThreshold: TimeSpan.FromSeconds(90),
            watchdogInterval: Timeout.InfiniteTimeSpan,
            maxConsecutiveStaleReconnects: 2);
        await pool.ConnectAsync(CancellationToken.None);

        // Strike 1
        now = now.AddSeconds(100);
        pool.CheckLiveness();
        await WaitUntilAsync(() => pool.GetHealth().Shards[0].ReconnectCount == 1 && pool.GetHealth().Shards[0].State == "Connected");

        // Strike 2
        now = now.AddSeconds(100);
        pool.CheckLiveness();
        await WaitUntilAsync(() => pool.GetHealth().Shards[0].ReconnectCount == 2 && pool.GetHealth().Shards[0].State == "Connected");

        // Strike 3 exceeds cap -> transitions to Degraded without reconnecting again
        now = now.AddSeconds(100);
        pool.CheckLiveness();
        Assert.Equal("Degraded", pool.GetHealth().Shards[0].State);
        Assert.Equal(2, pool.GetHealth().Shards[0].ReconnectCount);

        // Receiving a message resets strikes and restores Connected state
        now = now.AddSeconds(5);
        factory.Clients[0].EmitMessage("{\"event\":\"heartbeat\"}");
        Assert.Equal("Connected", pool.GetHealth().Shards[0].State);
        Assert.Equal(now, pool.GetHealth().Shards[0].LastMessageUtc);
    }

    [Fact]
    public async Task REQ014_AC04_Pool_SubscribeAndUnsubscribeDuringShardReconnect_IsConsistent()
    {
        var factory = new FakeWsClientFactory();
        var connectGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var pool = new FubonNeoWebSocketPool(
            factory.Create,
            _ => { },
            maxSubscriptionsPerShard: 2,
            maxShards: 1,
            reconnectDelayProvider: _ => TimeSpan.FromMilliseconds(2),
            watchdogInterval: Timeout.InfiniteTimeSpan);
        await pool.ConnectAsync(CancellationToken.None);
        await pool.SubscribeAsync("S0", MarketDataType.Quote, false, CancellationToken.None);
        await pool.SubscribeAsync("S1", MarketDataType.Quote, false, CancellationToken.None);

        var shard0 = factory.Clients[0];
        shard0.SubscribeHistory.Clear();
        shard0.ConnectGate = connectGate.Task;
        shard0.SimulateUnexpectedDisconnect("drop");
        await WaitUntilAsync(() => pool.GetHealth().Shards[0].State == "Reconnecting");

        // Unsubscribing while disconnected must succeed and free capacity without throwing on dead socket.
        await pool.UnsubscribeAsync("S0", MarketDataType.Quote, false, CancellationToken.None);
        Assert.Equal(1, pool.GetHealth().TotalSubscriptions);

        // Subscribing while the sole shard is reconnecting must queue onto it and be subscribed once reconnected.
        await pool.SubscribeAsync("S2", MarketDataType.Trade, false, CancellationToken.None);
        Assert.Equal(2, pool.GetHealth().TotalSubscriptions);

        connectGate.SetResult();
        await WaitUntilAsync(() => pool.GetHealth().Shards[0].State == "Connected" && pool.GetHealth().Shards[0].ReconnectCount == 1);

        Assert.Equal(2, shard0.SubscribeHistory.Count);
        Assert.Contains(("S1", MarketDataType.Quote, false), shard0.SubscribeHistory);
        Assert.Contains(("S2", MarketDataType.Trade, false), shard0.SubscribeHistory);
        Assert.DoesNotContain(("S0", MarketDataType.Quote, false), shard0.SubscribeHistory);
    }

    [Fact]
    public async Task REQ014_AC04_Pool_ConcurrentDisposeAsync_IsIdempotent()
    {
        var factory = new FakeWsClientFactory();
        var pool = new FubonNeoWebSocketPool(
            factory.Create,
            _ => { },
            maxSubscriptionsPerShard: 1,
            maxShards: 3,
            watchdogInterval: Timeout.InfiniteTimeSpan);
        await pool.ConnectAsync(CancellationToken.None);
        await pool.SubscribeAsync("S0", MarketDataType.Quote, false, CancellationToken.None);
        await pool.SubscribeAsync("S1", MarketDataType.Quote, false, CancellationToken.None);

        await Task.WhenAll(
            pool.DisposeAsync().AsTask(),
            pool.DisposeAsync().AsTask(),
            pool.DisposeAsync().AsTask());

        Assert.All(factory.Clients, c =>
        {
            Assert.False(c.IsConnected);
            Assert.Equal(1, c.DisconnectCount);
        });
    }

    [Fact]
    public async Task REQ014_AC04_Pool_SubscribeOnDegradedShardAtMaxShards_SendsSubscribeImmediately()
    {
        var factory = new FakeWsClientFactory();
        var now = new DateTimeOffset(2027, 1, 1, 9, 0, 0, TimeSpan.Zero);
        await using var pool = new FubonNeoWebSocketPool(
            factory.Create,
            _ => { },
            maxSubscriptionsPerShard: 2,
            maxShards: 1,
            utcClock: () => now,
            reconnectDelayProvider: _ => TimeSpan.FromMilliseconds(2),
            staleThreshold: TimeSpan.FromSeconds(90),
            watchdogInterval: Timeout.InfiniteTimeSpan,
            maxConsecutiveStaleReconnects: 1);
        await pool.ConnectAsync(CancellationToken.None);
        await pool.SubscribeAsync("S0", MarketDataType.Quote, false, CancellationToken.None);

        // Exhaust the 1 allowed stale reconnect strike, then exceed it so the connected shard enters Degraded.
        now = now.AddSeconds(100);
        pool.CheckLiveness();
        await WaitUntilAsync(() => pool.GetHealth().Shards[0].ReconnectCount == 1 && pool.GetHealth().Shards[0].State == "Connected");

        now = now.AddSeconds(100);
        pool.CheckLiveness();
        Assert.Equal("Degraded", pool.GetHealth().Shards[0].State);
        Assert.True(factory.Clients[0].IsConnected);

        factory.Clients[0].SubscribeHistory.Clear();

        // Subscribing on a connected Degraded shard at maxShards must immediately send SubscribeAsync on the socket.
        await pool.SubscribeAsync("S1", MarketDataType.Trade, false, CancellationToken.None);

        Assert.Equal(2, pool.GetHealth().TotalSubscriptions);
        Assert.Contains(("S1", MarketDataType.Trade, false), factory.Clients[0].SubscribeHistory);
    }

    [Fact]
    public async Task REQ014_AC04_Pool_ConcurrentDisposeWithDisconnectAndUnsubscribe_DoesNotThrowObjectDisposedException()
    {
        var factory = new FakeWsClientFactory();
        var subscribeEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var subscribeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pool = new FubonNeoWebSocketPool(
            factory.Create,
            _ => { },
            maxSubscriptionsPerShard: 2,
            maxShards: 1,
            watchdogInterval: Timeout.InfiniteTimeSpan);
        await pool.ConnectAsync(CancellationToken.None);
        await pool.SubscribeAsync("S0", MarketDataType.Quote, false, CancellationToken.None);

        var client = factory.Clients[0];
        client.SubscribeEntered = subscribeEntered;
        client.SubscribeGate = subscribeGate.Task;

        // Hold _mutationGate while _disposed is still false so DisposeAsync, DisconnectAsync, and
        // UnsubscribeAsync all pass their fast-path _disposed check and queue on _mutationGate.WaitAsync.
        var subscribeTask = pool.SubscribeAsync("S1", MarketDataType.Trade, false, CancellationToken.None);
        await subscribeEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));

        var disposeTask = pool.DisposeAsync().AsTask();
        var disconnectTask = pool.DisconnectAsync(CancellationToken.None);
        var unsubscribeTask = pool.UnsubscribeAsync("S0", MarketDataType.Quote, false, CancellationToken.None);

        await Task.Delay(30);
        subscribeGate.SetResult();

        await Task.WhenAll(subscribeTask, disposeTask, disconnectTask, unsubscribeTask);

        Assert.False(client.IsConnected);
        Assert.Equal(1, client.DisconnectCount);
    }

    [Fact]
    public async Task REQ014_AC04_Pool_DelayedDisconnectCallbackWhileReconnecting_DoesNotClobberReconnectingState()
    {
        var factory = new FakeWsClientFactory();
        var connectEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connectGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var pool = new FubonNeoWebSocketPool(
            factory.Create,
            _ => { },
            maxSubscriptionsPerShard: 2,
            maxShards: 1,
            reconnectDelayProvider: _ => TimeSpan.FromMilliseconds(2),
            watchdogInterval: Timeout.InfiniteTimeSpan);
        await pool.ConnectAsync(CancellationToken.None);
        await pool.SubscribeAsync("S0", MarketDataType.Quote, false, CancellationToken.None);

        var shard0 = factory.Clients[0];
        shard0.ConnectEntered = connectEntered;
        shard0.ConnectGate = connectGate.Task;

        shard0.SimulateUnexpectedDisconnect("initial-drop");

        // Wait until ReconnectShardLoopAsync has completed the intentional DisconnectAsync reset
        // (so SetIntentionalDisconnect(false) has already executed) and is awaiting ConnectAsync.
        await connectEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal("Reconnecting", pool.GetHealth().Shards[0].State);

        // Simulate a delayed SDK OnClose/OnDisconnected callback arriving after intentional disconnect reset cleared.
        shard0.SimulateUnexpectedDisconnect("delayed-sdk-close");

        Assert.Equal("Reconnecting", pool.GetHealth().Shards[0].State);

        connectGate.SetResult();
        await WaitUntilAsync(() => pool.GetHealth().Shards[0].State == "Connected" && pool.GetHealth().Shards[0].ReconnectCount == 1);
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs = 3000)
    {
        var deadline = DateTimeOffset.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (predicate())
            {
                return;
            }

            await Task.Delay(10);
        }

        Assert.True(predicate(), $"Condition was not met within {timeoutMs}ms.");
    }

    private sealed class FakeWsClientFactory
    {
        private readonly object _gate = new();

        public List<FakeWsClient> Clients { get; } = [];

        public IFubonFutOptWebSocketClient Create()
        {
            var client = new FakeWsClient();
            lock (_gate)
            {
                Clients.Add(client);
            }

            return client;
        }
    }

    private sealed class FakeWsClient : IFubonFutOptWebSocketClient
    {
        private int _connectCount;
        private int _disconnectCount;

        public bool IsConnected { get; private set; }

        public int ConnectCount => Volatile.Read(ref _connectCount);

        public int DisconnectCount => Volatile.Read(ref _disconnectCount);

        public int FailNextConnectCount { get; set; }

        public TaskCompletionSource? ConnectEntered { get; set; }

        public Task? ConnectGate { get; set; }

        public TaskCompletionSource? SubscribeEntered { get; set; }

        public Task? SubscribeGate { get; set; }

        public Action<string>? OnMessage { get; set; }

        public Action<string>? OnDisconnected { get; set; }

        public Action<string>? OnError { get; set; }

        public ConcurrentQueue<(string Symbol, MarketDataType Type, bool AfterHours)> SubscribeHistory { get; } = new();

        public ConcurrentQueue<(string Symbol, MarketDataType Type, bool AfterHours)> UnsubscribeHistory { get; } = new();

        public async Task ConnectAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ConnectEntered?.TrySetResult();
            if (ConnectGate is { } gate)
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            Interlocked.Increment(ref _connectCount);
            if (FailNextConnectCount > 0)
            {
                FailNextConnectCount--;
                throw new InvalidOperationException("Simulated handshake 502 failure.");
            }

            IsConnected = true;
        }

        public Task DisconnectAsync(CancellationToken cancellationToken)
        {
            _ = cancellationToken;
            Interlocked.Increment(ref _disconnectCount);
            IsConnected = false;
            OnDisconnected?.Invoke("client-disconnect");
            return Task.CompletedTask;
        }

        public async Task SubscribeAsync(
            string brokerSymbol,
            MarketDataType dataType,
            bool afterHours,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SubscribeEntered?.TrySetResult();
            if (SubscribeGate is { } gate)
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            if (!IsConnected)
            {
                throw new InvalidOperationException("Socket is not connected.");
            }

            SubscribeHistory.Enqueue((brokerSymbol, dataType, afterHours));
        }

        public Task UnsubscribeAsync(
            string brokerSymbol,
            MarketDataType dataType,
            bool afterHours,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsConnected)
            {
                throw new InvalidOperationException("Socket is not connected.");
            }

            UnsubscribeHistory.Enqueue((brokerSymbol, dataType, afterHours));
            return Task.CompletedTask;
        }

        public void EmitMessage(string message) => OnMessage?.Invoke(message);

        public void SimulateUnexpectedDisconnect(string reason)
        {
            IsConnected = false;
            OnDisconnected?.Invoke(reason);
        }
    }
}
