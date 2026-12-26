namespace QuantTrading.Application;

using QuantTrading.Adapters.Fubon;
using QuantTrading.DataCatalog;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.DataCatalog.Import;
using QuantTrading.DataValidation;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class MarketDataCatalogApplicationService : IAsyncDisposable
{
    private static readonly TimeZoneInfo Taipei = ResolveTaipei();
    private readonly ParquetDataCatalog _catalog;
    private readonly CatalogCoverageStore _coverage;
    private readonly LocalInstrumentCatalogStore _localCatalog;
    private readonly IFubonQuoteGateway _gateway;
    private readonly TaifexTradingCalendar _calendar;
    private readonly Func<bool> _runtimeActive;
    private readonly object _gate = new();
    private readonly Dictionary<string, LiveInstrumentState> _live = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> _quoteLogicalAliases = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, LivePersistenceSlot> _livePersistenceByLogical = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<TradeTick> _pendingTicks = [];
    private readonly List<Bar> _pendingClosedBars = [];
    private BackfillStatus _backfill = BackfillStatus.Idle;
    private Timer? _flushTimer;

    public MarketDataCatalogApplicationService(
        DataCatalogOptions catalogOptions,
        string localCatalogPath,
        string holidayCalendarPath,
        IFubonQuoteGateway gateway,
        Func<bool>? runtimeActive = null)
    {
        ArgumentNullException.ThrowIfNull(catalogOptions);
        _catalog = new ParquetDataCatalog(catalogOptions);
        _coverage = new CatalogCoverageStore(catalogOptions.RootDirectory);
        _localCatalog = new LocalInstrumentCatalogStore(localCatalogPath);
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        var holidays = Directory.Exists(holidayCalendarPath)
            ? TaifexHolidayCalendar.LoadFromDirectory(holidayCalendarPath)
            : TaifexHolidayCalendar.LoadFromFile(holidayCalendarPath);
        _calendar = new TaifexTradingCalendar(holidays);
        _runtimeActive = runtimeActive ?? (() => false);
    }

    public LocalInstrumentCatalogStore LocalCatalog => _localCatalog;

    public ParquetDataCatalog Catalog => _catalog;

    public string CatalogRootDirectory => _catalog.Store.RootDirectory;

    public bool IsQuoteSessionActive => _gateway.IsConnected;

    public bool IsTradingRuntimeActive => _runtimeActive();

    public object GetSessionStatus() =>
        new
        {
            quoteSessionActive = _gateway.IsConnected,
            tradingRuntimeActive = _runtimeActive(),
            historyApiCalls = _gateway.HistoryApiCalls,
        };

    public async Task StartQuoteSessionAsync(FubonNeoConnectionOptions options, CancellationToken cancellationToken)
    {
        await _gateway.ConnectAsync(options, cancellationToken).ConfigureAwait(false);
        _flushTimer ??= new Timer(_ => _ = FlushPendingAsync(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    public async Task StopQuoteSessionAsync(CancellationToken cancellationToken)
    {
        await FlushPendingAsync().ConfigureAwait(false);
        await _gateway.DisconnectAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<FubonDirectoryEntry>> ListRemoteAsync(
        string assetClass,
        string? query,
        CancellationToken cancellationToken)
    {
        EnsureQuoteSession();
        var parsed = ParseAssetClass(assetClass);
        var rows = await _gateway.ListDirectoryAsync(parsed, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(query))
        {
            return rows;
        }

        return rows
            .Where(r =>
                r.InstrumentId.Contains(query, StringComparison.OrdinalIgnoreCase)
                || r.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (r.Product?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();
    }

    public IReadOnlyList<object> ListLocal()
    {
        return _localCatalog.List()
            .Select(i => (object)new
            {
                i.InstrumentId,
                i.AssetClass,
                i.BrokerSymbol,
                i.Name,
                i.Product,
                i.ContractMonth,
                i.StrikePrice,
                i.CallPut,
                i.Exchange,
                i.EndDate,
                i.Continuous,
                i.Verified,
                tick = _coverage.GetSnapshot(i.InstrumentId, "tick"),
                oneMinute = _coverage.GetSnapshot(i.InstrumentId, "1m"),
                oneDay = _coverage.GetSnapshot(i.InstrumentId, "1d"),
            })
            .ToList();
    }

    public LocalCatalogInstrument Adopt(FubonDirectoryEntry entry) => _localCatalog.Adopt(entry);

    public CatalogCoverageSnapshot GetCoverage(string instrumentId, string kind) =>
        _coverage.GetSnapshot(instrumentId, kind);

    public BackfillStatus GetBackfillStatus()
    {
        lock (_gate)
        {
            return _backfill;
        }
    }

    public async Task<BackfillStatus> BackfillAsync(BackfillRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateBackfillRequest(request);
        EnsureQuoteSession();
        var instrument = ResolveInstrument(ResolveApiSymbolCode(request));
        if (instrument.Continuous || instrument.InstrumentId.Contains('!', StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Continuous symbols cannot be written to the authoritative backtest catalog.");
        }

        return await RunBackfillAsync(instrument, request, cancellationToken).ConfigureAwait(false);
    }

    private static string ResolveApiSymbolCode(BackfillRequest request)
    {
        var api = string.IsNullOrWhiteSpace(request.ApiSymbolCode)
            ? request.InstrumentId!
            : request.ApiSymbolCode!.Trim();
        return api;
    }

    public async Task<MultiSessionBackfillResult> BackfillAllRequestedSessionsAsync(
        BackfillRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var sessions = MarketDataBackfillSessions.ResolveFubonStorageSessions(request.Session);
        if (sessions.Count == 1)
        {
            var status = await BackfillAsync(request, cancellationToken).ConfigureAwait(false);
            return MultiSessionBackfillResult.FromOutcomes([new SessionBackfillOutcome(sessions[0], status)]);
        }

        var outcomes = new List<SessionBackfillOutcome>(sessions.Count);
        foreach (var session in sessions)
        {
            try
            {
                var status = await BackfillAsync(
                    MarketDataBackfillSessions.WithSession(request, session),
                    cancellationToken).ConfigureAwait(false);
                outcomes.Add(new SessionBackfillOutcome(session, status));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                outcomes.Add(new SessionBackfillOutcome(
                    session,
                    new BackfillStatus("failed", 0, _gateway.HistoryApiCalls, 0, ex.Message)));
            }
        }

        return MultiSessionBackfillResult.FromOutcomes(outcomes);
    }

    public async Task<BackfillStatus> BackfillOutrightInstrumentAsync(
        BackfillRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateBackfillRequest(request);
        EnsureQuoteSession();
        var instrument = ResolveInstrument(request.InstrumentId!);
        return await RunBackfillAsync(instrument, request, cancellationToken).ConfigureAwait(false);
    }

    public async Task<BackfillStatus> BackfillOutrightInstrumentAsync(
        FubonDirectoryEntry instrument,
        BackfillRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(instrument);
        ArgumentNullException.ThrowIfNull(request);
        ValidateBackfillRequest(request);
        EnsureQuoteSession();
        return await RunBackfillAsync(instrument, request, cancellationToken).ConfigureAwait(false);
    }

    private async Task<BackfillStatus> RunBackfillAsync(
        FubonDirectoryEntry instrument,
        BackfillRequest request,
        CancellationToken cancellationToken)
    {
        SetBackfill(new BackfillStatus("running", 0, 0, 0, null));
        try
        {
            if (string.Equals(request.Kind, "tick", StringComparison.OrdinalIgnoreCase))
            {
                await BackfillTicksAsync(instrument, request, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await BackfillBarsAsync(instrument, request, cancellationToken).ConfigureAwait(false);
            }

            var done = new BackfillStatus("completed", _backfill.RowsWritten, _gateway.HistoryApiCalls, _backfill.RateLimitWaits, null);
            SetBackfill(done);
            return done;
        }
        catch (Exception ex)
        {
            SetBackfill(new BackfillStatus("failed", _backfill.RowsWritten, _gateway.HistoryApiCalls, _backfill.RateLimitWaits, ex.Message));
            throw;
        }
    }

    public Task EnsureHistoryAsync(
        string instrumentId,
        string interval,
        long fromUtcSeconds,
        long toUtcSeconds,
        string? session,
        CancellationToken cancellationToken) =>
        EnsureHistoryAsync(
            instrumentId,
            interval,
            fromUtcSeconds,
            toUtcSeconds,
            session,
            cancellationToken,
            storageSourceId: null,
            storageSymbolCode: null);

    public async Task EnsureHistoryAsync(
        string instrumentId,
        string interval,
        long fromUtcSeconds,
        long toUtcSeconds,
        string? session,
        CancellationToken cancellationToken,
        string? storageSourceId,
        string? storageSymbolCode)
    {
        if (!_gateway.IsConnected
            || _localCatalog.TryGet(instrumentId) is null
            || string.IsNullOrWhiteSpace(session))
        {
            return;
        }

        var from = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(fromUtcSeconds), Taipei).DateTime);
        var to = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(toUtcSeconds), Taipei).DateTime);
        if (to < from)
        {
            return;
        }

        var normalized = interval.Trim().ToLowerInvariant();
        var kind = normalized is "1d" or "1w" ? "1d" : "1m";
        await BackfillAsync(
            new BackfillRequest
            {
                InstrumentId = instrumentId,
                Kind = kind,
                FromTaipei = from.ToString("yyyy-MM-dd"),
                ToTaipei = to.ToString("yyyy-MM-dd"),
                Session = session,
                StorageSourceId = storageSourceId,
                StorageSymbolCode = storageSymbolCode,
            },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task SubscribeAsync(string instrumentId, string session, CancellationToken cancellationToken) =>
        await SubscribeAsync(instrumentId, session, brokerInstrumentId: null, storageSourceId: null, storageSymbolCode: null, cancellationToken)
            .ConfigureAwait(false);

    public async Task SubscribeAsync(
        string logicalInstrumentId,
        string session,
        string? brokerInstrumentId,
        CancellationToken cancellationToken) =>
        await SubscribeAsync(logicalInstrumentId, session, brokerInstrumentId, storageSourceId: null, storageSymbolCode: null, cancellationToken)
            .ConfigureAwait(false);

    public async Task SubscribeAsync(
        string logicalInstrumentId,
        string session,
        string? brokerInstrumentId,
        string? storageSourceId,
        string? storageSymbolCode,
        CancellationToken cancellationToken)
    {
        EnsureQuoteSession();
        var physical = string.IsNullOrWhiteSpace(brokerInstrumentId) ? logicalInstrumentId : brokerInstrumentId;
        lock (_gate)
        {
            RegisterLivePersistenceSlot(logicalInstrumentId, storageSourceId, storageSymbolCode);
            if (!string.Equals(physical, logicalInstrumentId, StringComparison.OrdinalIgnoreCase))
            {
                if (!_quoteLogicalAliases.TryGetValue(physical, out var logicals))
                {
                    logicals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    _quoteLogicalAliases[physical] = logicals;
                }

                logicals.Add(logicalInstrumentId);
            }
        }

        var instrument = ResolveInstrument(physical);
        await _gateway.SubscribeTradesAsync(instrument, session, OnLiveTrade, cancellationToken).ConfigureAwait(false);
    }

    internal void RegisterLivePersistenceSlot(string logicalInstrumentId, string? storageSourceId, string? storageSymbolCode)
    {
        if (string.IsNullOrWhiteSpace(logicalInstrumentId)
            || string.IsNullOrWhiteSpace(storageSourceId)
            || string.IsNullOrWhiteSpace(storageSymbolCode))
        {
            return;
        }

        _livePersistenceByLogical[logicalInstrumentId.Trim().ToUpperInvariant()] = new LivePersistenceSlot(
            CatalogDataSourceIds.Normalize(storageSourceId),
            storageSymbolCode.Trim().ToUpperInvariant());
    }

    public Bar? GetLastBar(InstrumentId instrumentId, BarType barType)
    {
        lock (_gate)
        {
            if (!TryGetLiveState(instrumentId.Value, out var state))
            {
                return null;
            }

            return string.Equals(barType.Value, "1d", StringComparison.Ordinal) ? state.LastDaily : state.LastMinute;
        }
    }

    private bool TryGetLiveState(string instrumentId, out LiveInstrumentState state)
    {
        if (_live.TryGetValue(instrumentId, out state!))
        {
            return true;
        }

        foreach (var pair in _quoteLogicalAliases)
        {
            if (!pair.Value.Contains(instrumentId))
            {
                continue;
            }

            if (_live.TryGetValue(pair.Key, out state!))
            {
                return true;
            }
        }

        state = null!;
        return false;
    }

    public async ValueTask DisposeAsync()
    {
        _flushTimer?.Dispose();
        lock (_gate)
        {
            foreach (var state in _live.Values)
            {
                if (state.LastMinute is { } minute)
                {
                    _pendingClosedBars.Add(minute with { IsClosed = true });
                    state.LastMinute = null;
                }

                if (state.LastDaily is { } daily)
                {
                    _pendingClosedBars.Add(daily with { IsClosed = true });
                    state.LastDaily = null;
                }
            }
        }

        await FlushPendingAsync().ConfigureAwait(false);
        await _gateway.DisposeAsync().ConfigureAwait(false);
    }

    private async Task BackfillBarsAsync(
        FubonDirectoryEntry instrument,
        BackfillRequest request,
        CancellationToken cancellationToken)
    {
        var from = DateOnly.Parse(request.FromTaipei!);
        var to = DateOnly.Parse(request.ToTaipei!);
        var kind = request.Kind!;
        var session = NormalizeSession(instrument, request.Session!);
        var missing = MissingDays(instrument.InstrumentId, kind, session, from, to);
        if (missing.Count == 0)
        {
            return;
        }

        var rangeStart = missing[0];
        var rangeEnd = missing[^1];
        foreach (var chunk in ChunkDays(rangeStart, rangeEnd, 364))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var history = await _gateway.GetHistoricalBarsAsync(
                new FubonHistoryQuery
                {
                    Instrument = instrument,
                    Kind = kind,
                    FromTaipei = chunk.From,
                    ToTaipei = chunk.To,
                    Session = session,
                },
                cancellationToken).ConfigureAwait(false);

            if (history.NotFound || history.Rows.Count == 0)
            {
                foreach (var day in EnumerateTradingDays(chunk.From, chunk.To))
                {
                    _coverage.MarkNoData(instrument.InstrumentId, kind, session, day.ToString("yyyy-MM-dd"));
                }

                continue;
            }

            var bars = history.Rows
                .Select(row => ToBar(instrument, kind, row))
                .GroupBy(b => b.StartTimestamp.Value)
                .Select(g => g.Last())
                .OrderBy(b => b.StartTimestamp.Value)
                .ToList();
            foreach (var bar in bars)
            {
                BarInvariants.Validate(bar);
            }

            var report = BarSeriesValidator.Validate(bars);
            if (report.Issues.Count > 0)
            {
                throw new InvalidDataException($"Bar series validation failed: {report.Issues[0].Code}");
            }

            await _catalog.MergeBarsAsync(
                bars,
                new InstrumentId(ResolveStorageSymbolCode(request, instrument.InstrumentId)),
                new BarType(kind),
                "fubon-history",
                cancellationToken,
                ResolveStorageSourceId(request)).ConfigureAwait(false);
            AddRows(bars.Count);
            foreach (var day in bars.Select(b => TaipeiDay(b.StartTimestamp)).Distinct())
            {
                _coverage.MarkCovered(instrument.InstrumentId, kind, session, day);
            }
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Taipei).DateTime);
        if (kind == "1m" && to >= today)
        {
            var intra = await _gateway.GetIntradayBarsAsync(instrument, session, cancellationToken).ConfigureAwait(false);
            if (!intra.NotFound && intra.Rows.Count > 0)
            {
                var bars = intra.Rows.Select(row => ToBar(instrument, "1m", row)).ToList();
                await _catalog.MergeBarsAsync(
                    bars,
                    new InstrumentId(ResolveStorageSymbolCode(request, instrument.InstrumentId)),
                    new BarType("1m"),
                    "fubon-intraday",
                    cancellationToken,
                    ResolveStorageSourceId(request)).ConfigureAwait(false);
                AddRows(bars.Count);
                _coverage.MarkCovered(instrument.InstrumentId, "1m", session, today.ToString("yyyy-MM-dd"));
            }
        }
    }

    private async Task BackfillTicksAsync(
        FubonDirectoryEntry instrument,
        BackfillRequest request,
        CancellationToken cancellationToken)
    {
        var from = DateOnly.Parse(request.FromTaipei!);
        var to = DateOnly.Parse(request.ToTaipei!);
        var latest = LatestTradingDay();
        if (from < latest || to < latest)
        {
            throw new InvalidOperationException("Fubon does not provide historical ticks before the latest trading session.");
        }

        var session = NormalizeSession(instrument, request.Session!);
        if (_coverage.IsCovered(instrument.InstrumentId, "tick", session, latest.ToString("yyyy-MM-dd")))
        {
            return;
        }

        var result = await _gateway.GetLatestSessionTicksAsync(instrument, session, cancellationToken).ConfigureAwait(false);
        if (result.NotFound || result.Rows.Count == 0)
        {
            _coverage.MarkNoData(instrument.InstrumentId, "tick", session, latest.ToString("yyyy-MM-dd"));
            return;
        }

        var receive = new UtcNanoseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L);
        var ticks = result.Rows
            .Select(row => FubonHistoryJsonParser.ToTradeTick(instrument, row, receive))
            .OrderBy(t => t.EventTimestamp.Value)
            .ToList();
        await _catalog.MergeTicksAsync(
            ticks,
            new InstrumentId(ResolveStorageSymbolCode(request, instrument.InstrumentId)),
            "fubon-intraday-trades",
            cancellationToken,
            ResolveStorageSourceId(request)).ConfigureAwait(false);
        AddRows(ticks.Count);
        _coverage.MarkCovered(instrument.InstrumentId, "tick", session, latest.ToString("yyyy-MM-dd"));
    }

    private void OnLiveTrade(TradeTick trade)
    {
        if (trade.IsTrial || trade.Price.Value <= 0 || trade.Quantity.Value <= 0)
        {
            return;
        }

        lock (_gate)
        {
            if (!_live.TryGetValue(trade.InstrumentId.Value, out var state))
            {
                state = new LiveInstrumentState();
                _live[trade.InstrumentId.Value] = state;
            }

            if (TryRollMinute(state.LastMinute, trade, out var nextMinute, out var closedMinute))
            {
                _pendingClosedBars.Add(closedMinute);
            }

            state.LastMinute = nextMinute;
            if (TryRollDaily(state.LastDaily, trade, out var nextDaily, out var closedDaily))
            {
                _pendingClosedBars.Add(closedDaily);
            }

            state.LastDaily = nextDaily;
            if (_quoteLogicalAliases.TryGetValue(trade.InstrumentId.Value, out var logicals))
            {
                foreach (var logical in logicals)
                {
                    _live[logical] = state;
                }
            }

            _pendingTicks.Add(trade);
            if (_pendingTicks.Count >= 50)
            {
                var tickSnapshot = _pendingTicks.ToList();
                _pendingTicks.Clear();
                var barSnapshot = _pendingClosedBars.ToList();
                _pendingClosedBars.Clear();
                _ = FlushLiveAsync(tickSnapshot, barSnapshot);
            }
        }
    }

    private static bool TryRollMinute(Bar? forming, TradeTick trade, out Bar next, out Bar closed)
    {
        closed = null!;
        var start = trade.EventTimestamp.Value / 60_000_000_000L * 60_000_000_000L;
        var end = start + 60_000_000_000L;
        if (forming is null || forming.StartTimestamp.Value != start)
        {
            if (forming is not null)
            {
                closed = forming with { IsClosed = true };
            }

            next = NewBar(trade, "1m", start, end);
            return forming is not null;
        }

        next = forming with
        {
            High = new Price(Math.Max(forming.High.Value, trade.Price.Value)),
            Low = new Price(Math.Min(forming.Low.Value, trade.Price.Value)),
            Close = trade.Price,
            Volume = new Quantity(forming.Volume.Value + trade.Quantity.Value),
        };
        return false;
    }

    private bool TryRollDaily(Bar? forming, TradeTick trade, out Bar next, out Bar closed)
    {
        closed = null!;
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(
            DateTimeOffset.FromUnixTimeMilliseconds(trade.EventTimestamp.Value / 1_000_000L),
            Taipei).DateTime);
        var start = TaipeiMidnightNs(day);
        var end = TaipeiMidnightNs(NextTradingDay(day));
        if (forming is null || forming.StartTimestamp.Value != start.Value)
        {
            if (forming is not null)
            {
                closed = forming with { IsClosed = true };
            }

            next = NewBar(trade, "1d", start.Value, end.Value);
            return forming is not null;
        }

        next = forming with
        {
            High = new Price(Math.Max(forming.High.Value, trade.Price.Value)),
            Low = new Price(Math.Min(forming.Low.Value, trade.Price.Value)),
            Close = trade.Price,
            Volume = new Quantity(forming.Volume.Value + trade.Quantity.Value),
        };
        return false;
    }

    private static Bar NewBar(TradeTick trade, string barType, long start, long end) =>
        new()
        {
            InstrumentId = trade.InstrumentId,
            BarType = new BarType(barType),
            Open = trade.Price,
            High = trade.Price,
            Low = trade.Price,
            Close = trade.Price,
            Volume = trade.Quantity,
            StartTimestamp = new UtcNanoseconds(start),
            EndTimestamp = new UtcNanoseconds(end),
            IsClosed = false,
            Source = "fubon-live",
        };

    private async Task FlushPendingAsync()
    {
        List<TradeTick> tickSnapshot;
        List<Bar> barSnapshot;
        lock (_gate)
        {
            if (_pendingTicks.Count == 0 && _pendingClosedBars.Count == 0)
            {
                return;
            }

            tickSnapshot = _pendingTicks.ToList();
            _pendingTicks.Clear();
            barSnapshot = _pendingClosedBars.ToList();
            _pendingClosedBars.Clear();
        }

        await FlushLiveAsync(tickSnapshot, barSnapshot).ConfigureAwait(false);
    }

    private async Task FlushLiveAsync(IReadOnlyList<TradeTick> ticks, IReadOnlyList<Bar> bars)
    {
        if (ticks.Count > 0)
        {
            await FlushTicksAsync(ticks).ConfigureAwait(false);
        }

        if (bars.Count > 0)
        {
            await FlushClosedBarsAsync(bars).ConfigureAwait(false);
        }
    }

    private async Task FlushClosedBarsAsync(IReadOnlyList<Bar> bars)
    {
        foreach (var group in bars.GroupBy(b => (b.InstrumentId.Value, b.BarType.Value)))
        {
            var closed = group.Where(b => b.IsClosed).ToList();
            if (closed.Count == 0)
            {
                continue;
            }

            foreach (var target in ResolveLivePersistenceTargets(group.Key.Item1))
            {
                var rewritten = closed
                    .Select(b => b with { InstrumentId = new InstrumentId(target.SymbolCode) })
                    .ToList();
                await _catalog.MergeBarsAsync(
                    rewritten,
                    new InstrumentId(target.SymbolCode),
                    new BarType(group.Key.Item2),
                    "fubon-live",
                    CancellationToken.None,
                    target.StorageSourceId).ConfigureAwait(false);
            }
        }
    }

    private async Task FlushTicksAsync(IReadOnlyList<TradeTick> ticks)
    {
        foreach (var group in ticks.GroupBy(t => t.InstrumentId.Value))
        {
            foreach (var target in ResolveLivePersistenceTargets(group.Key))
            {
                var rewritten = group
                    .Select(t => t with { InstrumentId = new InstrumentId(target.SymbolCode) })
                    .ToList();
                await _catalog.MergeTicksAsync(
                    rewritten,
                    new InstrumentId(target.SymbolCode),
                    "fubon-live",
                    CancellationToken.None,
                    target.StorageSourceId).ConfigureAwait(false);
            }
        }
    }

    private IReadOnlyList<LivePersistenceSlot> ResolveLivePersistenceTargets(string physicalInstrumentId)
    {
        lock (_gate)
        {
            var targets = new List<LivePersistenceSlot>();
            if (_quoteLogicalAliases.TryGetValue(physicalInstrumentId, out var logicals))
            {
                foreach (var logical in logicals)
                {
                    if (_livePersistenceByLogical.TryGetValue(logical, out var slot))
                    {
                        targets.Add(slot);
                    }
                }
            }

            if (_livePersistenceByLogical.TryGetValue(physicalInstrumentId, out var direct))
            {
                targets.Add(direct);
            }

            if (targets.Count == 0)
            {
                targets.Add(new LivePersistenceSlot(CatalogDataSourceIds.Fubon, physicalInstrumentId));
            }

            return targets
                .DistinctBy(t => $"{t.StorageSourceId}|{t.SymbolCode}", StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    private readonly record struct LivePersistenceSlot(string StorageSourceId, string SymbolCode);

    private Bar ToBar(FubonDirectoryEntry instrument, string kind, FubonHistoryBar row)
    {
        UtcNanoseconds start;
        UtcNanoseconds end;
        if (kind == "1d")
        {
            var day = DateOnly.FromDateTime(row.StartTaipei.DateTime);
            start = TaipeiMidnightNs(day);
            end = TaipeiMidnightNs(NextTradingDay(day));
        }
        else
        {
            start = new UtcNanoseconds(row.StartTaipei.ToUnixTimeMilliseconds() * 1_000_000L);
            end = new UtcNanoseconds(start.Value + 60_000_000_000L);
        }

        return new Bar
        {
            InstrumentId = new InstrumentId(instrument.InstrumentId),
            BarType = new BarType(kind),
            Open = new Price(row.Open),
            High = new Price(row.High),
            Low = new Price(row.Low),
            Close = new Price(row.Close),
            Volume = new Quantity(row.Volume),
            StartTimestamp = start,
            EndTimestamp = end,
            IsClosed = true,
            Source = "fubon-history",
        };
    }

    private List<DateOnly> MissingDays(string instrumentId, string kind, string session, DateOnly from, DateOnly to)
    {
        var missing = new List<DateOnly>();
        foreach (var day in EnumerateTradingDays(from, to))
        {
            if (!_coverage.IsCovered(instrumentId, kind, session, day.ToString("yyyy-MM-dd")))
            {
                missing.Add(day);
            }
        }

        return missing;
    }

    private IEnumerable<DateOnly> EnumerateTradingDays(DateOnly from, DateOnly to)
    {
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            if (_calendar.IsTradingDay(day))
            {
                yield return day;
            }
        }
    }

    private static IEnumerable<(DateOnly From, DateOnly To)> ChunkDays(DateOnly from, DateOnly to, int maxSpan)
    {
        var cursor = from;
        while (cursor <= to)
        {
            var end = cursor.AddDays(maxSpan - 1);
            if (end > to)
            {
                end = to;
            }

            yield return (cursor, end);
            cursor = end.AddDays(1);
        }
    }

    private FubonDirectoryEntry ResolveInstrument(string instrumentId)
    {
        var local = _localCatalog.TryGet(instrumentId);
        if (local is not null)
        {
            return _localCatalog.ToDirectoryEntry(local);
        }

        return new FubonDirectoryEntry
        {
            InstrumentId = instrumentId,
            AssetClass = instrumentId.All(char.IsDigit) ? FubonQuoteAssetClass.Stock : FubonQuoteAssetClass.Future,
            BrokerSymbol = instrumentId,
            Name = instrumentId,
            Product = instrumentId.Length >= 3 ? instrumentId[..3] : instrumentId,
            Continuous = instrumentId.Contains('!', StringComparison.Ordinal),
        };
    }

    private DateOnly LatestTradingDay()
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Taipei).DateTime);
        var cursor = today;
        while (!_calendar.IsTradingDay(cursor))
        {
            cursor = cursor.AddDays(-1);
        }

        return cursor;
    }

    private DateOnly NextTradingDay(DateOnly day)
    {
        var cursor = day.AddDays(1);
        while (!_calendar.IsTradingDay(cursor))
        {
            cursor = cursor.AddDays(1);
        }

        return cursor;
    }

    private UtcNanoseconds TaipeiMidnightNs(DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Taipei);
        return new UtcNanoseconds(new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L);
    }

    private string TaipeiDay(UtcNanoseconds timestamp)
    {
        var local = TimeZoneInfo.ConvertTime(
            DateTimeOffset.FromUnixTimeMilliseconds(timestamp.Value / 1_000_000L),
            Taipei);
        return DateOnly.FromDateTime(local.DateTime).ToString("yyyy-MM-dd");
    }

    private static string NormalizeSession(FubonDirectoryEntry instrument, string session)
    {
        if (instrument.AssetClass == FubonQuoteAssetClass.Stock)
        {
            return "regular";
        }

        if (string.Equals(session, "afterhours", StringComparison.OrdinalIgnoreCase))
        {
            return "afterhours";
        }

        if (string.Equals(session, "regular", StringComparison.OrdinalIgnoreCase))
        {
            return "regular";
        }

        throw new InvalidOperationException("Session must be regular or afterhours.");
    }

    private static string ResolveStorageSourceId(BackfillRequest request) =>
        string.IsNullOrWhiteSpace(request.StorageSourceId)
            ? CatalogDataSourceIds.Fubon
            : CatalogDataSourceIds.Normalize(request.StorageSourceId);

    private static string ResolveStorageSymbolCode(BackfillRequest request, string fallback) =>
        string.IsNullOrWhiteSpace(request.StorageSymbolCode)
            ? (string.IsNullOrWhiteSpace(request.InstrumentId) ? fallback : request.InstrumentId.Trim())
            : request.StorageSymbolCode.Trim();

    private static void ValidateBackfillRequest(BackfillRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.InstrumentId)
            || string.IsNullOrWhiteSpace(request.Kind)
            || string.IsNullOrWhiteSpace(request.FromTaipei)
            || string.IsNullOrWhiteSpace(request.ToTaipei)
            || string.IsNullOrWhiteSpace(request.Session))
        {
            throw new InvalidOperationException("Backfill requires instrumentId, kind, from, to, and session.");
        }

        if (request.Kind is not ("tick" or "1m" or "1d"))
        {
            throw new InvalidOperationException("Backfill kind must be tick, 1m, or 1d.");
        }
    }

    private static FubonQuoteAssetClass ParseAssetClass(string assetClass) =>
        assetClass.Trim().ToLowerInvariant() switch
        {
            "future" or "futures" => FubonQuoteAssetClass.Future,
            "option" or "options" => FubonQuoteAssetClass.Option,
            "stock" or "stocks" => FubonQuoteAssetClass.Stock,
            _ => throw new InvalidOperationException("assetClass must be future, option, or stock."),
        };

    private void EnsureQuoteSession()
    {
        if (!_gateway.IsConnected)
        {
            throw new InvalidOperationException("Quote session is not connected. Start market-data login first.");
        }
    }

    private void SetBackfill(BackfillStatus status)
    {
        lock (_gate)
        {
            _backfill = status;
        }
    }

    private void AddRows(int count)
    {
        lock (_gate)
        {
            _backfill = _backfill with { RowsWritten = _backfill.RowsWritten + count };
        }
    }

    private static TimeZoneInfo ResolveTaipei()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Taipei Standard Time");
        }
    }

    private sealed class LiveInstrumentState
    {
        public Bar? LastMinute { get; set; }

        public Bar? LastDaily { get; set; }
    }

    public async Task<CatalogImportResult> ImportManualAsync(
        MarketDataManualImportRequest request,
        string importProfilesDirectory,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.SymbolCode))
        {
            throw new InvalidOperationException("symbolCode is required.");
        }

        if (string.IsNullOrWhiteSpace(request.FilePath) || !File.Exists(request.FilePath))
        {
            throw new FileNotFoundException("Import file was not found.", request.FilePath);
        }

        if (string.IsNullOrWhiteSpace(request.SourceId))
        {
            throw new InvalidOperationException("sourceId is required.");
        }

        var sourceId = CatalogDataSourceIds.Normalize(request.SourceId);
        var code = request.SymbolCode.Trim();
        var extension = Path.GetExtension(request.FilePath).ToLowerInvariant();
        if (extension is ".parquet")
        {
            var barType = new BarType(string.IsNullOrWhiteSpace(request.Resolution) ? "1m" : request.Resolution.Trim());
            if (request.ImportTicks)
            {
                var tickWrite = await _catalog.Store.ImportTickParquetFromFileAsync(
                    request.FilePath,
                    new InstrumentId(code),
                    Path.GetFileName(request.FilePath),
                    sourceId,
                    cancellationToken).ConfigureAwait(false);
                return new CatalogImportResult
                {
                    AcceptedRows = 0,
                    RejectedRows = 0,
                    ValidationReport = new CatalogImportValidationReport([]),
                    OutputParquetPath = tickWrite.ParquetPath,
                    DatasetManifestVersion = tickWrite.ManifestVersion,
                };
            }

            var barWrite = await _catalog.Store.ImportBarParquetFromFileAsync(
                request.FilePath,
                new InstrumentId(code),
                barType,
                Path.GetFileName(request.FilePath),
                sourceId,
                cancellationToken).ConfigureAwait(false);
            return new CatalogImportResult
            {
                AcceptedRows = 0,
                RejectedRows = 0,
                ValidationReport = new CatalogImportValidationReport([]),
                OutputParquetPath = barWrite.ParquetPath,
                DatasetManifestVersion = barWrite.ManifestVersion,
            };
        }

        var profileId = request.ProfileId?.Trim();
        if (string.IsNullOrWhiteSpace(profileId))
        {
            profileId = request.ImportTicks ? "tick-event-ns.csv" : "bar-1m-start-ns.csv";
        }

        return await _catalog.ImportFromProfileAsync(
            new CatalogImportRequest
            {
                ImportProfilesDirectory = importProfilesDirectory,
                ProfileId = profileId,
                SourceFilePath = request.FilePath!,
                InstrumentId = new InstrumentId(code),
                StorageSourceId = sourceId,
                StorageSymbolCode = code,
            },
            cancellationToken).ConfigureAwait(false);
    }
}

public sealed class BackfillRequest
{
    public string? InstrumentId { get; init; }

    public string? Kind { get; init; }

    public string? FromTaipei { get; init; }

    public string? ToTaipei { get; init; }

    public string? Session { get; init; }

    /// <summary>Broker API symbol to query (defaults to InstrumentId).</summary>
    public string? ApiSymbolCode { get; init; }

    /// <summary>Catalog partition to merge into (custom, fubon, taifex). Defaults to fubon.</summary>
    public string? StorageSourceId { get; init; }

    /// <summary>Storage code under the partition (defaults to InstrumentId).</summary>
    public string? StorageSymbolCode { get; init; }
}

public sealed record BackfillStatus(
    string State,
    int RowsWritten,
    int ApiCalls,
    int RateLimitWaits,
    string? Error)
{
    public static BackfillStatus Idle { get; } = new("idle", 0, 0, 0, null);
}
