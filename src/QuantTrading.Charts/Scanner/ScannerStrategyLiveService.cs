namespace QuantTrading.Charts.Scanner;

using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using QuantTrading.Abstractions;
using QuantTrading.Abstractions.RuntimeLogging;
using QuantTrading.Application;
using QuantTrading.Core.Kernel;
using QuantTrading.Domain;
using QuantTrading.Strategy;

public sealed record ScannerWsShardHealthDto(
    int ShardIndex,
    string State,
    int SubscriptionCount,
    int MaxSubscriptions,
    DateTimeOffset? LastMessageUtc,
    int ReconnectCount);

public sealed record ScannerWsPoolHealthDto(
    int ActiveShards,
    int MaxShards,
    int TotalSubscriptions,
    int CapacitySubscriptions,
    IReadOnlyList<ScannerWsShardHealthDto> Shards)
{
    public static ScannerWsPoolHealthDto Empty { get; } = new(
        ActiveShards: 0,
        MaxShards: ScannerStrategyLiveService.MaxShards,
        TotalSubscriptions: 0,
        CapacitySubscriptions: ScannerStrategyLiveService.MaxTotalSubscriptions,
        Shards: []);
}

public sealed class ScannerUniverseSpec
{
    public string UniverseSource { get; set; } = "taifex-all-calendar-spreads";

    public ScannerUniverseFilterDto UniverseFilter { get; set; } = new();

    public bool SubscribeBooks { get; set; } = true;

    public bool SubscribeTrades { get; set; } = true;

    public string? ExcludeEntryId { get; set; }

    public int? SymbolCount { get; set; }
}

public sealed record ScannerSubscriptionBudgetDto(
    int SymbolCount,
    int ChannelsPerSymbol,
    int TotalSubscriptions,
    int RequiredShards,
    int MaxShards,
    int MaxSubscriptionsPerShard,
    int MaxTotalSubscriptions,
    int CurrentActiveSubscriptions,
    int CombinedTotalSubscriptions,
    int CombinedRequiredShards,
    bool WithinLimit,
    string? Warning);

public sealed class ScannerRegisteredStrategyDto
{
    public required string Id { get; init; }

    public required string DisplayName { get; init; }

    public required string Description { get; init; }

    public bool IsScript { get; init; }

    public string? SourceFile { get; init; }

    public string Kind { get; init; } = nameof(StrategyKind.MultiSymbolScanner);

    public IReadOnlyList<ChartStrategyParameterDto> Parameters { get; init; } = [];

    public IReadOnlyList<ScannerColumnDto> Columns { get; init; } = [];
}

public sealed class ScannerEntrySummaryDto
{
    public required ScannerStrategyEntry Entry { get; init; }

    public required string State { get; init; }

    public string? LastError { get; init; }

    public int MonitoredSymbols { get; init; }

    public int OpenPositions { get; init; }

    public int WorkingOrders { get; init; }

    public decimal RealizedPnL { get; init; }

    public decimal UnrealizedPnL { get; init; }

    public decimal TotalPnL { get; init; }
}

public sealed class ScannerBootstrapDto
{
    public string? SelectedEntryId { get; init; }

    public IReadOnlyList<ScannerStrategyEntry> Entries { get; init; } = [];

    public IReadOnlyList<ScannerEntrySummaryDto> EntrySummaries { get; init; } = [];

    public IReadOnlyList<ScannerRegisteredStrategyDto> RegisteredStrategies { get; init; } = [];

    public required ScannerWsPoolHealthDto PoolHealth { get; init; }

    public bool LiveCalendarSpreadOrdersEnabled { get; init; }
}

/// <summary>
/// Manages multi-symbol scanner strategy instances, universe resolution, WebSocket shard budget enforcement,
/// ADR-009/REQ-014 live execution gating, global Kill Switch flattening, and throttled SSE streaming.
/// </summary>
public sealed class ScannerStrategyLiveService : IDisposable
{
    public const int MaxShards = 7;
    public const int MaxSubscriptionsPerShard = 300;
    public const int MaxTotalSubscriptions = MaxShards * MaxSubscriptionsPerShard;
    public static readonly TimeSpan DefaultStreamThrottleInterval = TimeSpan.FromMilliseconds(250);

    private const int StreamSubscriberChannelCapacity = 16;

    private readonly ScannerStrategyStore _store;
    private readonly StrategyCatalog _strategyCatalog;
    private readonly ITradingApplicationService? _trading;
    private readonly Func<IReadOnlyList<string>>? _catalogSymbolProvider;
    private readonly Func<ScannerWsPoolHealthDto?>? _wsPoolHealthProvider;
    private readonly Func<bool> _enableLiveCalendarSpreadOrdersProvider;
    private readonly Func<string, bool>? _isAccountConnectedProvider;
    private readonly IClock _clock;
    private readonly IRuntimeLogSink? _logSink;
    private readonly TimeSpan _streamThrottleInterval;
    private readonly Func<Action<MarketDataEvent>, IDisposable>? _marketDataListenerRegistrar;
    private readonly Func<OrderRequest, string>? _liveOrderSubmitterOverride;
    private readonly Action<string>? _liveOrderCancelerOverride;
    private readonly Func<InstrumentId, decimal>? _pointValueResolver;

    private readonly object _lifecycleGate = new();
    private readonly object _subscriptionGate = new();
    private readonly Dictionary<MarketDataSubscriptionKey, int> _subscriptionRefCounts =
        new(MarketDataSubscriptionKeyComparer.Instance);
    private readonly ConcurrentDictionary<string, RunnerSession> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, EntryStreamHub> _streamHubs = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _disposeCts = new();
    private IDisposable? _marketListener;
    private ITradingKernel? _marketListenerKernel;
    private IDisposable? _orderEventListener;
    private bool _disposed;

    public ScannerStrategyLiveService(
        ScannerStrategyStore store,
        StrategyCatalog strategyCatalog,
        ITradingApplicationService? trading = null,
        Func<IReadOnlyList<string>>? catalogSymbolProvider = null,
        Func<ScannerWsPoolHealthDto?>? wsPoolHealthProvider = null,
        Func<bool>? enableLiveCalendarSpreadOrdersProvider = null,
        Func<string, bool>? isAccountConnectedProvider = null,
        IClock? clock = null,
        IRuntimeLogSink? logSink = null,
        TimeSpan? streamThrottleInterval = null,
        Func<Action<MarketDataEvent>, IDisposable>? marketDataListenerRegistrar = null,
        Func<OrderRequest, string>? liveOrderSubmitterOverride = null,
        Action<string>? liveOrderCancelerOverride = null,
        Func<InstrumentId, decimal>? pointValueResolver = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _strategyCatalog = strategyCatalog ?? throw new ArgumentNullException(nameof(strategyCatalog));
        _trading = trading;
        _catalogSymbolProvider = catalogSymbolProvider;
        _wsPoolHealthProvider = wsPoolHealthProvider;
        _enableLiveCalendarSpreadOrdersProvider = enableLiveCalendarSpreadOrdersProvider ?? (static () => false);
        _isAccountConnectedProvider = isAccountConnectedProvider;
        _clock = clock ?? ServiceUtcClock.Instance;
        _logSink = logSink;
        _streamThrottleInterval = streamThrottleInterval is { } interval && interval > TimeSpan.Zero
            ? interval
            : DefaultStreamThrottleInterval;
        _marketDataListenerRegistrar = marketDataListenerRegistrar;
        _liveOrderSubmitterOverride = liveOrderSubmitterOverride;
        _liveOrderCancelerOverride = liveOrderCancelerOverride;
        _pointValueResolver = pointValueResolver;
    }

    public static ScannerSubscriptionBudgetDto EstimateSubscriptionBudget(
        int symbolCount,
        bool subscribeBooks,
        bool subscribeTrades)
    {
        if (symbolCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(symbolCount), "Symbol count cannot be negative.");
        }

        var channelsPerSymbol = (subscribeBooks ? 1 : 0) + (subscribeTrades ? 1 : 0);
        var totalSubscriptions = symbolCount * channelsPerSymbol;
        var requiredShards = ComputeRequiredShards(totalSubscriptions);
        var withinLimit = totalSubscriptions <= MaxTotalSubscriptions && requiredShards <= MaxShards;
        var warning = withinLimit
            ? null
            : string.Create(
                CultureInfo.InvariantCulture,
                $"Estimated {totalSubscriptions} subscriptions ({requiredShards} shards) exceeds the maximum limit of {MaxTotalSubscriptions} subscriptions across {MaxShards} WebSocket shards ({MaxSubscriptionsPerShard}/shard).");

        return new ScannerSubscriptionBudgetDto(
            SymbolCount: symbolCount,
            ChannelsPerSymbol: channelsPerSymbol,
            TotalSubscriptions: totalSubscriptions,
            RequiredShards: requiredShards,
            MaxShards: MaxShards,
            MaxSubscriptionsPerShard: MaxSubscriptionsPerShard,
            MaxTotalSubscriptions: MaxTotalSubscriptions,
            CurrentActiveSubscriptions: 0,
            CombinedTotalSubscriptions: totalSubscriptions,
            CombinedRequiredShards: requiredShards,
            WithinLimit: withinLimit,
            Warning: warning);
    }

    public ScannerSubscriptionBudgetDto EstimateSubscriptionBudget(ScannerUniverseSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var symbolCount = spec.SymbolCount.HasValue
            ? Math.Max(0, spec.SymbolCount.Value)
            : ResolveUniverse(spec.UniverseSource, spec.UniverseFilter).Count;
        var baseBudget = EstimateSubscriptionBudget(symbolCount, spec.SubscribeBooks, spec.SubscribeTrades);
        var currentActive = GetActiveSubscriptionsCount(spec.ExcludeEntryId);
        var combinedTotal = currentActive + baseBudget.TotalSubscriptions;
        var combinedShards = ComputeRequiredShards(combinedTotal);
        var withinLimit = baseBudget.WithinLimit
            && combinedTotal <= MaxTotalSubscriptions
            && combinedShards <= MaxShards;

        var warning = baseBudget.Warning;
        if (warning is null && !withinLimit)
        {
            warning = string.Create(
                CultureInfo.InvariantCulture,
                $"Combined active subscriptions ({currentActive} existing + {baseBudget.TotalSubscriptions} requested = {combinedTotal}) exceeds the maximum limit of {MaxTotalSubscriptions} across {MaxShards} WebSocket shards ({MaxSubscriptionsPerShard}/shard).");
        }

        return baseBudget with
        {
            CurrentActiveSubscriptions = currentActive,
            CombinedTotalSubscriptions = combinedTotal,
            CombinedRequiredShards = combinedShards,
            WithinLimit = withinLimit,
            Warning = warning,
        };
    }

    public ScannerBootstrapDto GetBootstrap()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _strategyCatalog.Refresh();
        var scannerStrategies = _strategyCatalog
            .EntriesByKind(StrategyKind.MultiSymbolScanner)
            .Select(MapRegisteredStrategy)
            .ToList();
        var document = _store.Load();
        var summaries = new List<ScannerEntrySummaryDto>(document.Entries.Count);
        foreach (var entry in document.Entries)
        {
            if (_sessions.TryGetValue(entry.Id, out var session))
            {
                var snap = session.Runner.CaptureSnapshot();
                summaries.Add(new ScannerEntrySummaryDto
                {
                    Entry = entry,
                    State = snap.State,
                    LastError = snap.LastError,
                    MonitoredSymbols = snap.Kpi.MonitoredSymbols,
                    OpenPositions = snap.Kpi.OpenPositions,
                    WorkingOrders = snap.Kpi.WorkingOrders,
                    RealizedPnL = snap.Kpi.RealizedPnL,
                    UnrealizedPnL = snap.Kpi.UnrealizedPnL,
                    TotalPnL = snap.Kpi.TotalPnL,
                });
            }
            else
            {
                var resolvedCount = ResolveUniverse(entry.UniverseSource, entry.UniverseFilter).Count;
                summaries.Add(new ScannerEntrySummaryDto
                {
                    Entry = entry,
                    State = "Stopped",
                    LastError = null,
                    MonitoredSymbols = resolvedCount,
                    OpenPositions = 0,
                    WorkingOrders = 0,
                    RealizedPnL = 0m,
                    UnrealizedPnL = 0m,
                    TotalPnL = 0m,
                });
            }
        }

        return new ScannerBootstrapDto
        {
            SelectedEntryId = document.SelectedEntryId,
            Entries = document.Entries,
            EntrySummaries = summaries,
            RegisteredStrategies = scannerStrategies,
            PoolHealth = ResolvePoolHealth(),
            LiveCalendarSpreadOrdersEnabled = _enableLiveCalendarSpreadOrdersProvider(),
        };
    }

    public Task<ScannerStrategyEntry> SaveEntryAsync(
        ScannerStrategyEntry entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);

        lock (_lifecycleGate)
        {
            var document = _store.Load();
            if (string.IsNullOrWhiteSpace(entry.Id))
            {
                entry.Id = $"scanner-{Guid.NewGuid():N}"[..16];
            }
            else
            {
                entry.Id = entry.Id.Trim();
            }

            var existingIndex = document.Entries.FindIndex(
                e => string.Equals(e.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
            if (existingIndex >= 0)
            {
                document.Entries[existingIndex] = entry;
            }
            else
            {
                document.Entries.Add(entry);
            }

            document.SelectedEntryId ??= entry.Id;
            _store.Save(document);

            var reloaded = _store.Load();
            var saved = reloaded.Entries.First(
                e => string.Equals(e.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
            return Task.FromResult(saved);
        }
    }

    public async Task<bool> DeleteEntryAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);

        var trimmed = id.Trim();
        RunnerSession? removedSession = null;
        bool deleted;

        lock (_lifecycleGate)
        {
            var document = _store.Load();
            var removedCount = document.Entries.RemoveAll(
                e => string.Equals(e.Id, trimmed, StringComparison.OrdinalIgnoreCase));
            deleted = removedCount > 0;
            if (deleted)
            {
                _store.Save(document);
            }

            _sessions.TryRemove(trimmed, out removedSession);
        }

        if (removedSession is not null)
        {
            removedSession.Dispose();
            await ReleaseSessionSubscriptionsAsync(removedSession, cancellationToken).ConfigureAwait(false);
        }

        if (_streamHubs.TryRemove(trimmed, out var hub))
        {
            hub.Dispose();
        }

        return deleted;
    }

    public async Task<ScannerRunnerSnapshotDto> StartEntryAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);

        var trimmed = id.Trim();
        ScannerStrategyEntry entry;
        IReadOnlyList<InstrumentId> universe;
        RunnerSession? previousSession;
        RunnerSession newSession;

        lock (_lifecycleGate)
        {
            entry = FindStoredEntryLocked(trimmed)
                ?? throw new KeyNotFoundException($"Scanner strategy entry '{trimmed}' was not found.");

            universe = ResolveUniverse(entry.UniverseSource, entry.UniverseFilter);
            if (universe.Count == 0)
            {
                throw new InvalidOperationException(
                    $"Scanner entry '{entry.Id}' resolved to 0 symbols. Configure at least one valid symbol before starting.");
            }

            var channelsPerSymbol = (entry.SubscribeBooks ? 1 : 0) + (entry.SubscribeTrades ? 1 : 0);
            var requestedSubs = universe.Count * channelsPerSymbol;
            var activeOtherSubs = GetActiveSubscriptionsCount(excludeEntryId: entry.Id);
            var combinedSubs = activeOtherSubs + requestedSubs;
            if (requestedSubs > MaxTotalSubscriptions || combinedSubs > MaxTotalSubscriptions)
            {
                throw new InvalidOperationException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Subscription budget exceeded: entry '{entry.Id}' requires {requestedSubs} subscriptions ({universe.Count} symbols x {channelsPerSymbol} channels), bringing total active subscriptions to {combinedSubs}/{MaxTotalSubscriptions} (max {MaxShards} shards x {MaxSubscriptionsPerShard}/shard)."));
            }

            var isLive = string.Equals(entry.ExecutionMode, "live", StringComparison.OrdinalIgnoreCase);
            if (isLive)
            {
                ValidateLiveStartGate(entry);
            }

            var strategy = _strategyCatalog.CreateScanner(entry.StrategyId, entry.StrategyParameters);
            if (strategy is null)
            {
                _strategyCatalog.Refresh();
                strategy = _strategyCatalog.CreateScanner(entry.StrategyId, entry.StrategyParameters);
            }

            if (strategy is null)
            {
                throw new InvalidOperationException(
                    $"Scanner strategy '{entry.StrategyId}' was not found in StrategyCatalog.");
            }

            _sessions.TryRemove(entry.Id, out previousSession);

            Func<OrderRequest, string>? liveSubmitter = null;
            Action<string>? liveCanceler = null;
            ConcurrentDictionary<string, byte>? ownedLiveClientOrderIds = null;
            if (isLive)
            {
                ownedLiveClientOrderIds = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
                var innerSubmitter = _liveOrderSubmitterOverride ?? SubmitLiveOrderToKernel;
                liveSubmitter = req =>
                {
                    if (!string.IsNullOrWhiteSpace(req.ClientOrderId.Value))
                    {
                        ownedLiveClientOrderIds[req.ClientOrderId.Value] = 0;
                    }

                    var submittedId = innerSubmitter(req);
                    if (!string.IsNullOrWhiteSpace(submittedId))
                    {
                        ownedLiveClientOrderIds[submittedId] = 0;
                    }

                    return submittedId;
                };
                liveCanceler = _liveOrderCancelerOverride ?? CancelLiveOrderInKernel;
            }

            var runner = new ScannerStrategyRunner(
                entry,
                strategy,
                clock: _clock,
                logSink: _logSink,
                liveOrderSubmitter: liveSubmitter,
                liveOrderCanceler: liveCanceler,
                pointValueResolver: _pointValueResolver);
            runner.Start(universe);

            newSession = new RunnerSession(entry, runner, universe, requestedSubs, _clock, ownedLiveClientOrderIds);
            _sessions[entry.Id] = newSession;
            TryEnsureEventListenersLocked();
        }

        previousSession?.Dispose();

        try
        {
            await TrySubscribeMarketDataAsync(newSession, universe, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _sessions.TryRemove(KeyValuePair.Create(entry.Id, newSession));
            newSession.Dispose();
            await ReleaseSessionSubscriptionsAsync(newSession, CancellationToken.None).ConfigureAwait(false);
            if (previousSession is not null)
            {
                await ReleaseSessionSubscriptionsAsync(previousSession, CancellationToken.None).ConfigureAwait(false);
            }

            throw;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or OperationCanceledException)
        {
            if (string.Equals(entry.ExecutionMode, "live", StringComparison.OrdinalIgnoreCase))
            {
                _sessions.TryRemove(KeyValuePair.Create(entry.Id, newSession));
                newSession.Dispose();
                await ReleaseSessionSubscriptionsAsync(newSession, CancellationToken.None).ConfigureAwait(false);
                if (previousSession is not null)
                {
                    await ReleaseSessionSubscriptionsAsync(previousSession, CancellationToken.None).ConfigureAwait(false);
                }

                throw;
            }

            _logSink.LogStrategy(
                RuntimeLogLevel.Warn,
                "ScannerLive",
                $"Market data subscription warning for sim scanner '{entry.Id}': {ex.Message}");
        }

        if (previousSession is not null)
        {
            await ReleaseSessionSubscriptionsAsync(previousSession, cancellationToken).ConfigureAwait(false);
        }

        newSession.StartTimerIfConfigured(_disposeCts.Token);
        NotifyStreamHub(entry.Id);

        _logSink.LogStrategy(
            RuntimeLogLevel.Info,
            "ScannerLive",
            $"Scanner entry '{entry.Id}' started ({entry.ExecutionMode}, {universe.Count} symbols).");

        return newSession.Runner.CaptureSnapshot();
    }

    public async Task<ScannerRunnerSnapshotDto> StopEntryAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);

        var trimmed = id.Trim();
        if (_sessions.TryGetValue(trimmed, out var session))
        {
            session.StopTimer();
            session.Runner.Stop();
            await ReleaseSessionSubscriptionsAsync(session, cancellationToken).ConfigureAwait(false);
            NotifyStreamHub(trimmed);
            _logSink.LogStrategy(
                RuntimeLogLevel.Info,
                "ScannerLive",
                $"Scanner entry '{trimmed}' stopped.");
            return session.Runner.CaptureSnapshot();
        }

        if (FindStoredEntry(trimmed) is null)
        {
            throw new KeyNotFoundException($"Scanner strategy entry '{trimmed}' was not found.");
        }

        return GetSnapshot(trimmed);
    }

    public async Task<ScannerRunnerSnapshotDto> FlattenEntryAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);

        var trimmed = id.Trim();
        if (_sessions.TryGetValue(trimmed, out var session))
        {
            session.StopTimer();
            session.Runner.TriggerFlatten();
            await ReleaseSessionSubscriptionsAsync(session, cancellationToken).ConfigureAwait(false);
            NotifyStreamHub(trimmed);
            _logSink.LogStrategy(
                RuntimeLogLevel.Warn,
                "ScannerLive",
                $"Scanner entry '{trimmed}' flattened.");
            return session.Runner.CaptureSnapshot();
        }

        if (FindStoredEntry(trimmed) is null)
        {
            throw new KeyNotFoundException($"Scanner strategy entry '{trimmed}' was not found.");
        }

        return GetSnapshot(trimmed);
    }

    public int ActiveOrExposedSessionCount
    {
        get
        {
            if (_disposed)
            {
                return 0;
            }

            var count = 0;
            foreach (var session in _sessions.Values)
            {
                if (IsSessionRunningOrExposed(session))
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>
    /// Immediately flattens and stops all running scanner instances in response to a global Kill Switch trigger (REQ014_AC07).
    /// </summary>
    public int OnGlobalKillSwitchTriggered(string reason)
    {
        if (_disposed)
        {
            return 0;
        }

        var flattenedCount = 0;
        foreach (var pair in _sessions)
        {
            var session = pair.Value;
            if (!IsSessionRunningOrExposed(session))
            {
                continue;
            }

            session.StopTimer();
            session.Runner.TriggerFlatten();
            NotifyStreamHub(pair.Key);
            flattenedCount++;
        }

        _logSink.LogSystem(
            RuntimeLogLevel.Error,
            "ScannerKillSwitch",
            string.Create(
                CultureInfo.InvariantCulture,
                $"Global Kill Switch triggered ({reason}): flattened/stopped {flattenedCount} running scanner instance(s)."));

        return flattenedCount;
    }

    private static bool IsSessionRunningOrExposed(RunnerSession session)
    {
        if (string.Equals(session.Runner.State, "Running", StringComparison.Ordinal))
        {
            return true;
        }

        var snap = session.Runner.CaptureSnapshot();
        return snap.Kpi.OpenPositions > 0 || snap.Kpi.WorkingOrders > 0;
    }

    public ScannerRunnerSnapshotDto GetSnapshot(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var trimmed = id.Trim();
        if (_sessions.TryGetValue(trimmed, out var session))
        {
            return session.Runner.CaptureSnapshot();
        }

        var entry = FindStoredEntry(trimmed)
            ?? throw new KeyNotFoundException($"Scanner strategy entry '{trimmed}' was not found.");

        return BuildStoppedSnapshot(entry);
    }

    public ScannerSymbolDetailDto? GetSymbolDetail(string id, string symbol)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var trimmed = id.Trim();
        if (_sessions.TryGetValue(trimmed, out var session))
        {
            return session.Runner.GetSymbolDetail(symbol);
        }

        var entry = FindStoredEntry(trimmed)
            ?? throw new KeyNotFoundException($"Scanner strategy entry '{trimmed}' was not found.");

        if (string.IsNullOrWhiteSpace(symbol))
        {
            return null;
        }

        var universe = ResolveUniverse(entry.UniverseSource, entry.UniverseFilter);
        var match = universe.FirstOrDefault(
            u => string.Equals(u.Value, symbol.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match == default)
        {
            return null;
        }

        string? nearLeg = null;
        string? farLeg = null;
        if (CalendarSpreadSymbol.TryParse(match, out var spread, out _))
        {
            nearLeg = spread!.NearLeg.Value;
            farLeg = spread.FarLeg.Value;
        }

        return new ScannerSymbolDetailDto
        {
            Symbol = match.Value,
            NearLeg = nearLeg,
            FarLeg = farLeg,
            UpdatedAtMs = NowMs(),
        };
    }

    public async IAsyncEnumerable<ScannerStreamPatchDto> SubscribeStream(
        string id,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var trimmed = id.Trim();
        if (!_sessions.ContainsKey(trimmed) && FindStoredEntry(trimmed) is null)
        {
            throw new KeyNotFoundException($"Scanner strategy entry '{trimmed}' was not found.");
        }

        var hub = _streamHubs.GetOrAdd(trimmed, entryId => new EntryStreamHub(this, entryId, _streamThrottleInterval));
        var subscriberChannel = hub.AddSubscriber();

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposeCts.Token);
        try
        {
            await foreach (var patch in subscriberChannel.Reader.ReadAllAsync(linked.Token).ConfigureAwait(false))
            {
                yield return patch;
            }
        }
        finally
        {
            hub.RemoveSubscriber(subscriberChannel);
        }
    }

    public int ActiveStreamSubscriberCount(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return 0;
        }

        return _streamHubs.TryGetValue(id.Trim(), out var hub) ? hub.SubscriberCount : 0;
    }

    public void OnMarketDataEvent(MarketDataEvent marketEvent)
    {
        ArgumentNullException.ThrowIfNull(marketEvent);
        if (_disposed)
        {
            return;
        }

        switch (marketEvent)
        {
            case QuoteMarketDataEvent quoteEvent:
                OnQuote(quoteEvent.Quote);
                break;
            case TradeMarketDataEvent tradeEvent when !tradeEvent.Trade.IsTrial:
                OnTrade(tradeEvent.Trade);
                break;
        }
    }

    public void OnQuote(QuoteTick quote)
    {
        ArgumentNullException.ThrowIfNull(quote);
        if (_disposed)
        {
            return;
        }

        foreach (var session in _sessions.Values)
        {
            if (session.Entry.SubscribeBooks && session.ContainsSymbol(quote.InstrumentId))
            {
                session.Runner.OnQuote(quote);
            }
        }
    }

    public void OnTrade(TradeTick trade)
    {
        ArgumentNullException.ThrowIfNull(trade);
        if (_disposed || trade.IsTrial)
        {
            return;
        }

        foreach (var session in _sessions.Values)
        {
            if (session.Entry.SubscribeTrades && session.ContainsSymbol(trade.InstrumentId))
            {
                session.Runner.OnTrade(trade);
            }
        }
    }

    public void OnOrderEvent(OrderEvent orderEvent)
    {
        ArgumentNullException.ThrowIfNull(orderEvent);
        if (_disposed)
        {
            return;
        }

        var order = orderEvent.Order;
        var deliveredByOwnership = false;
        foreach (var session in _sessions.Values)
        {
            if (!session.IsLive)
            {
                continue;
            }

            if (session.OwnsLiveOrder(order) && MatchesOrderAccount(session, order))
            {
                session.Runner.OnOrderEvent(orderEvent);
                deliveredByOwnership = true;
            }
        }

        if (deliveredByOwnership)
        {
            return;
        }

        foreach (var session in _sessions.Values)
        {
            if (!session.IsLive)
            {
                continue;
            }

            if (session.ContainsSymbol(order.InstrumentId)
                && string.Equals(session.Entry.StrategyId, order.StrategyId.Value, StringComparison.OrdinalIgnoreCase)
                && MatchesOrderAccount(session, order))
            {
                session.Runner.OnOrderEvent(orderEvent);
            }
        }
    }

    private static bool MatchesOrderAccount(RunnerSession session, Order order)
    {
        if (order.AccountId is not { } orderAccount)
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(session.Entry.AccountId)
            && string.Equals(session.Entry.AccountId.Trim(), orderAccount.Value, StringComparison.OrdinalIgnoreCase);
    }

    public IReadOnlyList<InstrumentId> ResolveUniverse(
        string? universeSource,
        ScannerUniverseFilterDto? filter)
    {
        var effectiveFilter = filter ?? new ScannerUniverseFilterDto();
        var source = string.IsNullOrWhiteSpace(universeSource)
            ? "taifex-all-calendar-spreads"
            : universeSource.Trim();

        var candidates = new List<string>();
        var explicitSymbols = effectiveFilter.ExplicitSymbols ?? [];
        var hasPrefixOrExpiryFilters = (effectiveFilter.ProductPrefixes?.Count ?? 0) > 0
            || !string.IsNullOrWhiteSpace(effectiveFilter.MinNearExpiry)
            || !string.IsNullOrWhiteSpace(effectiveFilter.MaxFarExpiry);

        if (string.Equals(source, "custom-list", StringComparison.OrdinalIgnoreCase)
            || (explicitSymbols.Count > 0 && !hasPrefixOrExpiryFilters))
        {
            candidates.AddRange(explicitSymbols);
        }
        else
        {
            var catalogRaw = _catalogSymbolProvider?.Invoke() ?? [];
            CollectCatalogCandidates(catalogRaw, effectiveFilter.SpreadsOnly, candidates);
            if (explicitSymbols.Count > 0)
            {
                candidates.AddRange(explicitSymbols);
            }
        }

        var prefixSet = effectiveFilter.ProductPrefixes is { Count: > 0 }
            ? new HashSet<string>(
                effectiveFilter.ProductPrefixes
                    .Where(static p => !string.IsNullOrWhiteSpace(p))
                    .Select(static p => p.Trim().ToUpperInvariant()),
                StringComparer.OrdinalIgnoreCase)
            : null;
        var minNear = string.IsNullOrWhiteSpace(effectiveFilter.MinNearExpiry)
            ? null
            : effectiveFilter.MinNearExpiry.Trim();
        var maxFar = string.IsNullOrWhiteSpace(effectiveFilter.MaxFarExpiry)
            ? null
            : effectiveFilter.MaxFarExpiry.Trim();

        var result = new List<InstrumentId>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in candidates)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var trimmed = raw.Trim();
            var id = new InstrumentId(trimmed);
            var isSpread = CalendarSpreadSymbol.TryParse(id, out var spread, out _);

            if (effectiveFilter.SpreadsOnly && !isSpread)
            {
                continue;
            }

            if (isSpread && spread is not null)
            {
                if (prefixSet is not null && !prefixSet.Contains(spread.ProductRoot))
                {
                    continue;
                }

                if (minNear is not null && string.CompareOrdinal(spread.NearExpiryYyyyMm, minNear) < 0)
                {
                    continue;
                }

                if (maxFar is not null && string.CompareOrdinal(spread.FarExpiryYyyyMm, maxFar) > 0)
                {
                    continue;
                }
            }
            else if (prefixSet is not null)
            {
                var matchesPrefix = prefixSet.Any(
                    p => trimmed.StartsWith(p, StringComparison.OrdinalIgnoreCase));
                if (!matchesPrefix)
                {
                    continue;
                }
            }

            if (seen.Add(trimmed))
            {
                result.Add(id);
            }
        }

        return result;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _disposeCts.Cancel();

        foreach (var hub in _streamHubs.Values)
        {
            hub.Dispose();
        }

        _streamHubs.Clear();

        var remainingSessions = _sessions.Values.ToList();
        _sessions.Clear();

        foreach (var session in remainingSessions)
        {
            session.Dispose();
        }

        ReleaseAllSubscriptionsOnDispose(remainingSessions);

        _marketListener?.Dispose();
        _marketListener = null;
        _marketListenerKernel = null;
        _orderEventListener?.Dispose();
        _orderEventListener = null;
        _disposeCts.Dispose();
    }

    private static void CollectCatalogCandidates(
        IReadOnlyList<string> catalogRaw,
        bool spreadsOnly,
        List<string> destination)
    {
        if (catalogRaw.Count == 0)
        {
            return;
        }

        var outrightsByRoot = new Dictionary<string, List<(string Raw, string Expiry)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in catalogRaw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var trimmed = raw.Trim();
            var id = new InstrumentId(trimmed);
            if (CalendarSpreadSymbol.TryParse(id, out _, out _))
            {
                destination.Add(trimmed);
                continue;
            }

            if (!spreadsOnly)
            {
                destination.Add(trimmed);
            }

            if (CalendarSpreadSymbol.TryExtractLegComponents(id, out var root, out var expiry))
            {
                if (!outrightsByRoot.TryGetValue(root, out var list))
                {
                    list = [];
                    outrightsByRoot[root] = list;
                }

                list.Add((trimmed, expiry));
            }
        }

        foreach (var (_, legs) in outrightsByRoot)
        {
            var ordered = legs
                .DistinctBy(static l => l.Expiry, StringComparer.Ordinal)
                .OrderBy(static l => l.Expiry, StringComparer.Ordinal)
                .ToList();
            for (var i = 0; i < ordered.Count; i++)
            {
                for (var j = i + 1; j < ordered.Count; j++)
                {
                    destination.Add($"{ordered[i].Raw}/{ordered[j].Expiry}");
                }
            }
        }
    }

    private void ValidateLiveStartGate(ScannerStrategyEntry entry)
    {
        if (!_enableLiveCalendarSpreadOrdersProvider())
        {
            throw new InvalidOperationException(
                "Live calendar spread orders are disabled (EnableLiveCalendarSpreadOrders=false). Live execution requires ADR-009 / REQ-014 approval; switch executionMode to 'sim' to run with live quotes and simulated matching.");
        }

        if (string.IsNullOrWhiteSpace(entry.AccountId))
        {
            throw new InvalidOperationException(
                "AccountId is required to start a scanner strategy in 'live' execution mode.");
        }

        var accountId = entry.AccountId.Trim();
        var connected = _isAccountConnectedProvider is not null
            ? _isAccountConnectedProvider(accountId)
            : _trading is not null
                && _trading.IsMultiBrokerLiveRuntimeActive
                && _trading.GetTradingAccounts().Any(
                    a => string.Equals(a.AccountId.Value, accountId, StringComparison.OrdinalIgnoreCase));

        if (!connected)
        {
            throw new InvalidOperationException(
                $"Live execution requires an active live runtime and connected broker account for AccountId '{accountId}'.");
        }

        if (_trading?.TryGetActiveKernel() is TradingKernel kernel && kernel.RiskEngine.KillSwitch.IsTripped)
        {
            throw new InvalidOperationException(
                "Global Kill Switch is tripped; reset the Kill Switch before starting live scanner execution.");
        }
    }

    private string SubmitLiveOrderToKernel(OrderRequest request)
    {
        var kernel = _trading?.TryGetActiveKernel()
            ?? throw new InvalidOperationException("No active trading kernel for live scanner order submission.");
        kernel.Post(new SubmitOrderCommand
        {
            Request = request,
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = kernel.Clock.UtcNowNs,
        });
        return request.ClientOrderId.Value;
    }

    private void CancelLiveOrderInKernel(string clientOrderId)
    {
        var kernel = _trading?.TryGetActiveKernel();
        if (kernel is null)
        {
            return;
        }

        var open = kernel.Execution.GetOpenOrders().FirstOrDefault(
            o => string.Equals(o.ClientOrderId.Value, clientOrderId, StringComparison.Ordinal)
                || string.Equals(o.OrderId.Value, clientOrderId, StringComparison.Ordinal));
        if (open is null)
        {
            return;
        }

        kernel.Post(new CancelOrderCommand
        {
            OrderId = open.OrderId,
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = kernel.Clock.UtcNowNs,
        });
    }

    private void TryEnsureEventListenersLocked()
    {
        if (_trading is not null && _orderEventListener is null)
        {
            _orderEventListener = _trading.AddOrderEventListener(OnOrderEvent);
        }

        if (_marketDataListenerRegistrar is not null)
        {
            _marketListener ??= _marketDataListenerRegistrar(OnMarketDataEvent);
            return;
        }

        if (_trading is TradingApplicationService tradingApp && tradingApp.IsMultiBrokerLiveRuntimeActive)
        {
            var activeKernel = tradingApp.TryGetActiveKernel();
            if (_marketListener is not null && ReferenceEquals(_marketListenerKernel, activeKernel))
            {
                return;
            }

            _marketListener?.Dispose();
            _marketListener = tradingApp.AddMarketDataListener(OnMarketDataEvent);
            _marketListenerKernel = activeKernel;
        }
    }

    private async Task TrySubscribeMarketDataAsync(
        RunnerSession session,
        IReadOnlyList<InstrumentId> universe,
        CancellationToken cancellationToken)
    {
        if (_trading is null || !_trading.IsMultiBrokerLiveRuntimeActive)
        {
            return;
        }

        var entry = session.Entry;
        var accountIdStr = !string.IsNullOrWhiteSpace(entry.AccountId)
            ? entry.AccountId.Trim()
            : _trading.GetTradingAccounts().FirstOrDefault()?.AccountId.Value;
        if (string.IsNullOrWhiteSpace(accountIdStr))
        {
            return;
        }

        foreach (var symbol in universe)
        {
            if (entry.SubscribeBooks)
            {
                await AcquireSubscriptionAsync(
                        session,
                        new MarketDataSubscriptionKey(accountIdStr, symbol, MarketDataType.Quote),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (entry.SubscribeTrades)
            {
                await AcquireSubscriptionAsync(
                        session,
                        new MarketDataSubscriptionKey(accountIdStr, symbol, MarketDataType.Trade),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private async Task AcquireSubscriptionAsync(
        RunnerSession session,
        MarketDataSubscriptionKey key,
        CancellationToken cancellationToken)
    {
        bool shouldSubscribeWire;
        lock (_subscriptionGate)
        {
            if (!session.AddActiveSubscriptionLocked(key))
            {
                return;
            }

            _subscriptionRefCounts.TryGetValue(key, out var prev);
            _subscriptionRefCounts[key] = prev + 1;
            shouldSubscribeWire = prev == 0;
        }

        if (!shouldSubscribeWire)
        {
            return;
        }

        try
        {
            await _trading!.SubscribeMarketDataAsync(
                    new AccountId(key.AccountId),
                    key.InstrumentId,
                    key.DataType,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            lock (_subscriptionGate)
            {
                if (session.RemoveActiveSubscriptionLocked(key)
                    && _subscriptionRefCounts.TryGetValue(key, out var current))
                {
                    if (current <= 1)
                    {
                        _subscriptionRefCounts.Remove(key);
                    }
                    else
                    {
                        _subscriptionRefCounts[key] = current - 1;
                    }
                }
            }

            throw;
        }
    }

    private async Task ReleaseSessionSubscriptionsAsync(
        RunnerSession session,
        CancellationToken cancellationToken)
    {
        List<MarketDataSubscriptionKey> keysToUnsubscribe;
        lock (_subscriptionGate)
        {
            var held = session.TakeActiveSubscriptionsLocked();
            if (held.Count == 0)
            {
                return;
            }

            keysToUnsubscribe = [];
            foreach (var key in held)
            {
                if (!_subscriptionRefCounts.TryGetValue(key, out var count))
                {
                    continue;
                }

                if (count <= 1)
                {
                    _subscriptionRefCounts.Remove(key);
                    keysToUnsubscribe.Add(key);
                }
                else
                {
                    _subscriptionRefCounts[key] = count - 1;
                }
            }
        }

        if (_trading is null || !_trading.IsMultiBrokerLiveRuntimeActive || keysToUnsubscribe.Count == 0)
        {
            return;
        }

        foreach (var key in keysToUnsubscribe)
        {
            try
            {
                await _trading.UnsubscribeMarketDataAsync(
                        new AccountId(key.AccountId),
                        key.InstrumentId,
                        key.DataType,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Best-effort unsubscribe during stop/delete/dispose must not crash caller.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                _logSink.LogStrategy(
                    RuntimeLogLevel.Warn,
                    "ScannerLive",
                    $"Market data unsubscribe warning for '{key.InstrumentId.Value}' ({key.DataType}): {ex.Message}");
            }
        }
    }

    private void ReleaseAllSubscriptionsOnDispose(IReadOnlyList<RunnerSession> sessions)
    {
        List<MarketDataSubscriptionKey> keysToUnsubscribe;
        lock (_subscriptionGate)
        {
            keysToUnsubscribe = [];
            foreach (var session in sessions)
            {
                var held = session.TakeActiveSubscriptionsLocked();
                foreach (var key in held)
                {
                    if (!_subscriptionRefCounts.TryGetValue(key, out var count))
                    {
                        continue;
                    }

                    if (count <= 1)
                    {
                        _subscriptionRefCounts.Remove(key);
                        keysToUnsubscribe.Add(key);
                    }
                    else
                    {
                        _subscriptionRefCounts[key] = count - 1;
                    }
                }
            }

            if (_subscriptionRefCounts.Count > 0)
            {
                foreach (var remaining in _subscriptionRefCounts.Keys)
                {
                    keysToUnsubscribe.Add(remaining);
                }

                _subscriptionRefCounts.Clear();
            }
        }

        if (_trading is null || !_trading.IsMultiBrokerLiveRuntimeActive || keysToUnsubscribe.Count == 0)
        {
            return;
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        foreach (var key in keysToUnsubscribe)
        {
            try
            {
                _trading.UnsubscribeMarketDataAsync(
                        new AccountId(key.AccountId),
                        key.InstrumentId,
                        key.DataType,
                        cts.Token)
                    .GetAwaiter()
                    .GetResult();
            }
#pragma warning disable CA1031 // Best-effort unsubscribe during Dispose must not throw.
            catch (Exception)
#pragma warning restore CA1031
            {
            }
        }
    }

    private int GetActiveSubscriptionsCount(string? excludeEntryId)
    {
        var total = 0;
        foreach (var pair in _sessions)
        {
            if (excludeEntryId is not null
                && string.Equals(pair.Key, excludeEntryId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.Equals(pair.Value.Runner.State, "Running", StringComparison.Ordinal))
            {
                total += pair.Value.SubscriptionCount;
            }
        }

        return total;
    }

    private ScannerWsPoolHealthDto ResolvePoolHealth()
    {
        var provided = _wsPoolHealthProvider?.Invoke();
        if (provided is not null)
        {
            return provided;
        }

        var activeSubs = GetActiveSubscriptionsCount(excludeEntryId: null);
        if (activeSubs == 0)
        {
            return ScannerWsPoolHealthDto.Empty;
        }

        var activeShards = Math.Min(MaxShards, ComputeRequiredShards(activeSubs));
        var shards = new List<ScannerWsShardHealthDto>(activeShards);
        var remaining = activeSubs;
        for (var i = 0; i < activeShards; i++)
        {
            var shardSubs = Math.Min(MaxSubscriptionsPerShard, remaining);
            remaining -= shardSubs;
            shards.Add(new ScannerWsShardHealthDto(
                ShardIndex: i,
                State: "Simulated",
                SubscriptionCount: shardSubs,
                MaxSubscriptions: MaxSubscriptionsPerShard,
                LastMessageUtc: null,
                ReconnectCount: 0));
        }

        return new ScannerWsPoolHealthDto(
            ActiveShards: activeShards,
            MaxShards: MaxShards,
            TotalSubscriptions: activeSubs,
            CapacitySubscriptions: MaxTotalSubscriptions,
            Shards: shards);
    }

    private ScannerRegisteredStrategyDto MapRegisteredStrategy(StrategyCatalogEntry entry)
    {
        IReadOnlyList<ScannerColumnDto> columns = [];
        try
        {
            var instance = _strategyCatalog.CreateScanner(entry.Id, new Dictionary<string, string>(StringComparer.Ordinal));
            if (instance is not null)
            {
                columns = (instance.DeclareColumns() ?? [])
                    .Select(c => new ScannerColumnDto(
                        c.Key,
                        c.Label,
                        string.IsNullOrWhiteSpace(c.Align) ? "right" : c.Align))
                    .ToList();
            }
        }
#pragma warning disable CA1031 // Metadata discovery must not fail bootstrap if a user script throws in DeclareColumns.
        catch (Exception)
#pragma warning restore CA1031
        {
            columns = [];
        }

        return new ScannerRegisteredStrategyDto
        {
            Id = entry.Id,
            DisplayName = entry.DisplayName,
            Description = entry.Description,
            IsScript = entry.IsScript,
            SourceFile = entry.SourceFile,
            Kind = entry.Kind.ToString(),
            Parameters = entry.Parameters.Select(p => new ChartStrategyParameterDto(
                p.Name,
                p.DisplayName,
                p.Kind.ToString(),
                p.DefaultValue,
                p.Min,
                p.Max,
                p.Step)).ToList(),
            Columns = columns,
        };
    }

    private ScannerRunnerSnapshotDto BuildStoppedSnapshot(ScannerStrategyEntry entry)
    {
        var universe = ResolveUniverse(entry.UniverseSource, entry.UniverseFilter);
        var nowMs = NowMs();
        var rows = new List<ScannerRowSnapshotDto>(universe.Count);
        foreach (var sym in universe)
        {
            string? nearLeg = null;
            string? farLeg = null;
            if (CalendarSpreadSymbol.TryParse(sym, out var spread, out _))
            {
                nearLeg = spread!.NearLeg.Value;
                farLeg = spread.FarLeg.Value;
            }

            rows.Add(new ScannerRowSnapshotDto
            {
                Symbol = sym.Value,
                NearLeg = nearLeg,
                FarLeg = farLeg,
                UpdatedAtMs = nowMs,
            });
        }

        IReadOnlyList<ScannerColumnDto> columns = [];
        try
        {
            var instance = _strategyCatalog.CreateScanner(entry.StrategyId, entry.StrategyParameters);
            if (instance is not null)
            {
                columns = (instance.DeclareColumns() ?? [])
                    .Select(c => new ScannerColumnDto(
                        c.Key,
                        c.Label,
                        string.IsNullOrWhiteSpace(c.Align) ? "right" : c.Align))
                    .ToList();
            }
        }
#pragma warning disable CA1031 // Best-effort column preview for stopped snapshot.
        catch (Exception)
#pragma warning restore CA1031
        {
            columns = [];
        }

        return new ScannerRunnerSnapshotDto
        {
            EntryId = entry.Id,
            StrategyId = entry.StrategyId,
            ExecutionMode = entry.ExecutionMode,
            State = "Stopped",
            LastError = null,
            Kpi = new ScannerKpiSummaryDto { MonitoredSymbols = universe.Count },
            Columns = columns,
            Rows = rows,
            RecentLogs = [],
            CapturedAtMs = nowMs,
        };
    }

    private ScannerStrategyEntry? FindStoredEntry(string id)
    {
        lock (_lifecycleGate)
        {
            return FindStoredEntryLocked(id);
        }
    }

    private ScannerStrategyEntry? FindStoredEntryLocked(string id)
    {
        var document = _store.Load();
        return document.Entries.FirstOrDefault(
            e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    private void NotifyStreamHub(string entryId)
    {
        if (_streamHubs.TryGetValue(entryId, out var hub))
        {
            hub.FlushNow();
        }
    }

    private ScannerStreamPatchDto? ConsumePatchForStream(string entryId, ref string? lastState)
    {
        if (_sessions.TryGetValue(entryId, out var session))
        {
            var patch = session.Runner.ConsumeStreamPatch();
            var stateChanged = !string.Equals(patch.State, lastState, StringComparison.Ordinal);
            if (patch.UpdatedRows.Count == 0 && patch.Logs.Count == 0 && !stateChanged)
            {
                return null;
            }

            lastState = patch.State;
            return patch;
        }

        var entry = FindStoredEntry(entryId);
        if (entry is null)
        {
            return null;
        }

        if (string.Equals(lastState, "Stopped", StringComparison.Ordinal))
        {
            return null;
        }

        lastState = "Stopped";
        return new ScannerStreamPatchDto
        {
            EntryId = entryId,
            State = "Stopped",
            LastError = null,
            Kpi = new ScannerKpiSummaryDto
            {
                MonitoredSymbols = ResolveUniverse(entry.UniverseSource, entry.UniverseFilter).Count,
            },
            UpdatedRows = [],
            Logs = [],
            TimestampMs = NowMs(),
        };
    }

    private ScannerStreamPatchDto BuildHeartbeatPatch(string entryId)
    {
        if (_sessions.TryGetValue(entryId, out var session))
        {
            var snap = session.Runner.CaptureSnapshot();
            return new ScannerStreamPatchDto
            {
                EntryId = entryId,
                State = snap.State,
                LastError = snap.LastError,
                Kpi = snap.Kpi,
                UpdatedRows = [],
                Logs = [],
                TimestampMs = snap.CapturedAtMs,
            };
        }

        var entry = FindStoredEntry(entryId);
        var monitored = entry is null ? 0 : ResolveUniverse(entry.UniverseSource, entry.UniverseFilter).Count;
        return new ScannerStreamPatchDto
        {
            EntryId = entryId,
            State = "Stopped",
            LastError = null,
            Kpi = new ScannerKpiSummaryDto { MonitoredSymbols = monitored },
            UpdatedRows = [],
            Logs = [],
            TimestampMs = NowMs(),
        };
    }

    private long NowMs() => _clock.UtcNowNs / 1_000_000L;

    private static int ComputeRequiredShards(int totalSubscriptions) =>
        totalSubscriptions <= 0
            ? 0
            : (totalSubscriptions + MaxSubscriptionsPerShard - 1) / MaxSubscriptionsPerShard;

    private readonly record struct MarketDataSubscriptionKey(
        string AccountId,
        InstrumentId InstrumentId,
        MarketDataType DataType);

    private sealed class MarketDataSubscriptionKeyComparer : IEqualityComparer<MarketDataSubscriptionKey>
    {
        public static MarketDataSubscriptionKeyComparer Instance { get; } = new();

        public bool Equals(MarketDataSubscriptionKey x, MarketDataSubscriptionKey y) =>
            string.Equals(x.AccountId, y.AccountId, StringComparison.OrdinalIgnoreCase)
            && x.InstrumentId == y.InstrumentId
            && x.DataType == y.DataType;

        public int GetHashCode(MarketDataSubscriptionKey obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.AccountId),
                obj.InstrumentId,
                obj.DataType);
    }

    private sealed class RunnerSession : IDisposable
    {
        private readonly HashSet<InstrumentId> _symbolSet;
        private readonly IClock _clock;
        private readonly ConcurrentDictionary<string, byte>? _ownedLiveClientOrderIds;
        private readonly HashSet<MarketDataSubscriptionKey> _activeSubscriptions =
            new(MarketDataSubscriptionKeyComparer.Instance);
        private readonly object _timerGate = new();
        private CancellationTokenSource? _timerCts;
        private bool _disposed;

        public RunnerSession(
            ScannerStrategyEntry entry,
            ScannerStrategyRunner runner,
            IReadOnlyList<InstrumentId> universe,
            int subscriptionCount,
            IClock clock,
            ConcurrentDictionary<string, byte>? ownedLiveClientOrderIds = null)
        {
            Entry = entry;
            Runner = runner;
            SubscriptionCount = subscriptionCount;
            IsLive = string.Equals(entry.ExecutionMode, "live", StringComparison.OrdinalIgnoreCase);
            _symbolSet = new HashSet<InstrumentId>(universe);
            _clock = clock;
            _ownedLiveClientOrderIds = ownedLiveClientOrderIds;
        }

        public ScannerStrategyEntry Entry { get; }

        public ScannerStrategyRunner Runner { get; }

        public int SubscriptionCount { get; }

        public bool IsLive { get; }

        public bool ContainsSymbol(InstrumentId symbol) => _symbolSet.Contains(symbol);

        public bool AddActiveSubscriptionLocked(MarketDataSubscriptionKey key) =>
            _activeSubscriptions.Add(key);

        public bool RemoveActiveSubscriptionLocked(MarketDataSubscriptionKey key) =>
            _activeSubscriptions.Remove(key);

        public List<MarketDataSubscriptionKey> TakeActiveSubscriptionsLocked()
        {
            if (_activeSubscriptions.Count == 0)
            {
                return [];
            }

            var copy = _activeSubscriptions.ToList();
            _activeSubscriptions.Clear();
            return copy;
        }

        public bool OwnsLiveOrder(Order order)
        {
            if (_ownedLiveClientOrderIds is null)
            {
                return false;
            }

            return (!string.IsNullOrWhiteSpace(order.ClientOrderId.Value)
                    && _ownedLiveClientOrderIds.ContainsKey(order.ClientOrderId.Value))
                || (!string.IsNullOrWhiteSpace(order.OrderId.Value)
                    && _ownedLiveClientOrderIds.ContainsKey(order.OrderId.Value));
        }

        public void StartTimerIfConfigured(CancellationToken serviceToken)
        {
            if (Entry.TimerIntervalMs <= 0)
            {
                return;
            }

            lock (_timerGate)
            {
                if (_disposed || _timerCts is not null)
                {
                    return;
                }

                var interval = TimeSpan.FromMilliseconds(Entry.TimerIntervalMs);
                var cts = CancellationTokenSource.CreateLinkedTokenSource(serviceToken);
                _timerCts = cts;
                var ct = cts.Token;
                _ = Task.Run(async () =>
                {
                    using var timer = new PeriodicTimer(interval);
                    try
                    {
                        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                        {
                            if (!string.Equals(Runner.State, "Running", StringComparison.Ordinal))
                            {
                                break;
                            }

                            Runner.OnTimerTick(new UtcNanoseconds(_clock.UtcNowNs));
                        }
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    finally
                    {
                        lock (_timerGate)
                        {
                            if (ReferenceEquals(_timerCts, cts))
                            {
                                _timerCts = null;
                            }
                        }

                        cts.Dispose();
                    }
                }, CancellationToken.None);
            }
        }

        public void StopTimer()
        {
            CancellationTokenSource? cts;
            lock (_timerGate)
            {
                cts = _timerCts;
                _timerCts = null;
            }

            SafeCancel(cts);
        }

        public void Dispose()
        {
            CancellationTokenSource? cts;
            lock (_timerGate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                cts = _timerCts;
                _timerCts = null;
            }

            SafeCancel(cts);
            Runner.Dispose();
        }
    }

    private sealed class EntryStreamHub : IDisposable
    {
        private readonly ScannerStrategyLiveService _owner;
        private readonly string _entryId;
        private readonly TimeSpan _throttleInterval;
        private readonly object _gate = new();
        private readonly List<Channel<ScannerStreamPatchDto>> _subscribers = [];
        private CancellationTokenSource? _pumpCts;
        private string? _lastBroadcastState;
        private bool _disposed;

        public EntryStreamHub(ScannerStrategyLiveService owner, string entryId, TimeSpan throttleInterval)
        {
            _owner = owner;
            _entryId = entryId;
            _throttleInterval = throttleInterval;
        }

        public int SubscriberCount
        {
            get
            {
                lock (_gate)
                {
                    return _subscribers.Count;
                }
            }
        }

        public Channel<ScannerStreamPatchDto> AddSubscriber()
        {
            var channel = Channel.CreateBounded<ScannerStreamPatchDto>(
                new BoundedChannelOptions(StreamSubscriberChannelCapacity)
                {
                    FullMode = BoundedChannelFullMode.DropOldest,
                    SingleReader = true,
                    SingleWriter = false,
                });

            lock (_gate)
            {
                if (_disposed)
                {
                    channel.Writer.TryComplete();
                    return channel;
                }

                _subscribers.Add(channel);
                channel.Writer.TryWrite(_owner.BuildHeartbeatPatch(_entryId));
                EnsurePumpRunningLocked();
            }

            return channel;
        }

        public void RemoveSubscriber(Channel<ScannerStreamPatchDto> channel)
        {
            lock (_gate)
            {
                _subscribers.Remove(channel);
                channel.Writer.TryComplete();
                if (_subscribers.Count == 0)
                {
                    StopPumpLocked();
                }
            }
        }

        public void FlushNow()
        {
            Channel<ScannerStreamPatchDto>[] targets;
            ScannerStreamPatchDto? patch;
            lock (_gate)
            {
                if (_disposed || _subscribers.Count == 0)
                {
                    return;
                }

                patch = _owner.ConsumePatchForStream(_entryId, ref _lastBroadcastState);
                if (patch is null)
                {
                    return;
                }

                targets = _subscribers.ToArray();
            }

            foreach (var sub in targets)
            {
                sub.Writer.TryWrite(patch);
            }
        }

        public void Dispose()
        {
            Channel<ScannerStreamPatchDto>[] targets;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                StopPumpLocked();
                targets = _subscribers.ToArray();
                _subscribers.Clear();
            }

            foreach (var sub in targets)
            {
                sub.Writer.TryComplete();
            }
        }

        private void EnsurePumpRunningLocked()
        {
            if (_pumpCts is not null)
            {
                return;
            }

            var cts = CancellationTokenSource.CreateLinkedTokenSource(_owner._disposeCts.Token);
            _pumpCts = cts;
            var ct = cts.Token;
            _ = Task.Run(async () =>
            {
                using var timer = new PeriodicTimer(_throttleInterval);
                try
                {
                    while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                    {
                        FlushNow();
                    }
                }
                catch (OperationCanceledException)
                {
                }
                finally
                {
                    lock (_gate)
                    {
                        if (ReferenceEquals(_pumpCts, cts))
                        {
                            _pumpCts = null;
                        }
                    }

                    cts.Dispose();
                }
            }, CancellationToken.None);
        }

        private void StopPumpLocked()
        {
            var cts = _pumpCts;
            _pumpCts = null;
            _lastBroadcastState = null;
            SafeCancel(cts);
        }
    }

    private static void SafeCancel(CancellationTokenSource? cts)
    {
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private sealed class ServiceUtcClock : IClock
    {
        public static ServiceUtcClock Instance { get; } = new();

        public long UtcNowNs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;

        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

        public Guid Schedule(long timestampNs, Action callback) => Guid.NewGuid();

        public bool Cancel(Guid timerId) => false;
    }
}
