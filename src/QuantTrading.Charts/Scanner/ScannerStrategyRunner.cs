namespace QuantTrading.Charts.Scanner;

using System.Diagnostics;
using System.Globalization;
using QuantTrading.Abstractions;
using QuantTrading.Abstractions.RuntimeLogging;
using QuantTrading.Domain;
using QuantTrading.Strategy;

/// <summary>
/// Fault-isolated runtime host for a single <see cref="ScannerStrategyBase"/> instance supporting
/// simulated and live execution, per-strategy risk limits, dirty-row tracking, and bounded symbol detail buffers.
/// </summary>
public sealed class ScannerStrategyRunner : IDisposable
{
    public const int MaxSymbolEventHistory = 100;
    public const int MaxRunnerLogHistory = 200;
    public const int MaxOrderBookDepthLevels = 5;
    public const int MaxOrderEventDrainIterations = 256;

    private const long OneSecondNs = 1_000_000_000L;

    private readonly object _gate = new();
    private readonly ScannerStrategyEntry _entry;
    private readonly ScannerStrategyBase _strategy;
    private readonly IClock _clock;
    private readonly IRuntimeLogSink? _logSink;
    private readonly bool _isSimMode;
    private readonly ScannerSimulatedMatcher? _matcher;
    private readonly Func<OrderRequest, string>? _liveOrderSubmitter;
    private readonly Action<string>? _liveOrderCanceler;
    private readonly Func<InstrumentId, decimal>? _pointValueResolver;
    private readonly RunnerStrategyContext _context;

    private readonly List<InstrumentId> _universe = [];
    private readonly Dictionary<InstrumentId, SymbolRuntimeState> _symbols = new();
    private readonly Dictionary<string, InstrumentId> _symbolLookup = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<InstrumentId> _dirtySymbols = [];
    private readonly Queue<long> _orderSubmissionTimestampsNs = new();
    private readonly Queue<OrderEvent> _pendingStrategyOrderEvents = new();
    private readonly RingBuffer<ScannerLogEntryDto> _runnerLogs = new(MaxRunnerLogHistory);
    private readonly RingBuffer<ScannerLogEntryDto> _pendingStreamLogs = new(MaxRunnerLogHistory);
    private readonly Dictionary<string, Order> _liveWorkingOrders = new(StringComparer.Ordinal);
    private readonly Dictionary<InstrumentId, LivePositionState> _livePositions = new();
    private readonly HashSet<string> _appliedLiveFillIds = new(StringComparer.Ordinal);

    private HashSet<string>? _syncOrderEventClientIds;
    private IReadOnlyList<ScannerColumnDto> _columns = [];
    private string _state = "Stopped";
    private string? _lastError;
    private bool _flattened;
    private bool _flattenIssued;
    private bool _disposed;
    private long _totalQuotesProcessed;
    private long _totalTradesProcessed;
    private long _callbackCount;
    private double _totalCallbackMicros;
    private long _syntheticEventSeq;

    public ScannerStrategyRunner(
        ScannerStrategyEntry entry,
        ScannerStrategyBase strategy,
        IClock? clock = null,
        IRuntimeLogSink? logSink = null,
        ScannerSimulatedMatcher? simulatedMatcher = null,
        Func<OrderRequest, string>? liveOrderSubmitter = null,
        Action<string>? liveOrderCanceler = null,
        Func<InstrumentId, decimal>? pointValueResolver = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(strategy);

        _entry = entry;
        _strategy = strategy;
        _clock = clock ?? SystemUtcClock.Instance;
        _logSink = logSink;
        _isSimMode = !string.Equals(entry.ExecutionMode, "live", StringComparison.OrdinalIgnoreCase);
        _pointValueResolver = pointValueResolver;
        _matcher = _isSimMode
            ? simulatedMatcher ?? new ScannerSimulatedMatcher(
                entry.PointValueTwd,
                entry.FeePerLotTwd,
                pointValueResolver: ResolvePointValue)
            : null;
        _liveOrderSubmitter = liveOrderSubmitter;
        _liveOrderCanceler = liveOrderCanceler;
        _context = new RunnerStrategyContext(this);
    }

    public string EntryId => _entry.Id;

    public string StrategyId => _entry.StrategyId;

    public string ExecutionMode => _isSimMode ? "sim" : "live";

    public string State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    public void Start(IReadOnlyList<InstrumentId> universe)
    {
        ArgumentNullException.ThrowIfNull(universe);

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            _universe.Clear();
            _symbols.Clear();
            _symbolLookup.Clear();
            _dirtySymbols.Clear();
            _pendingStrategyOrderEvents.Clear();
            _pendingStreamLogs.Clear();
            _orderSubmissionTimestampsNs.Clear();
            _lastError = null;
            _flattened = false;
            _flattenIssued = false;
            _state = "Running";

            var nowMs = NowMs();
            var seen = new HashSet<InstrumentId>();
            foreach (var symbol in universe)
            {
                if (!seen.Add(symbol))
                {
                    continue;
                }

                _universe.Add(symbol);
                var state = CreateSymbolState(symbol, nowMs);
                _symbols[symbol] = state;
                _symbolLookup[symbol.Value] = symbol;
                _dirtySymbols.Add(symbol);
            }

            ExecuteIsolated("DeclareColumns", null, () =>
            {
                var declared = _strategy.DeclareColumns() ?? [];
                _columns = declared
                    .Select(c => new ScannerColumnDto(c.Key, c.Label, string.IsNullOrWhiteSpace(c.Align) ? "right" : c.Align))
                    .ToList();
            });

            if (string.Equals(_state, "Running", StringComparison.Ordinal))
            {
                ExecuteIsolated("OnStart", null, () => _strategy.OnStart(_context));
                DrainPendingOrderEventsLocked();
            }

            AppendRunnerLogLocked(
                StrategyLogLevel.Information,
                null,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Scanner runner '{_entry.Id}' started ({ExecutionMode}, {_universe.Count} symbols)."));
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_disposed || string.Equals(_state, "Stopped", StringComparison.Ordinal))
            {
                return;
            }

            var wasRunning = string.Equals(_state, "Running", StringComparison.Ordinal);
            _state = "Stopped";
            if (wasRunning)
            {
                InvokeOnStopLocked(faultOnException: true);
            }

            if (string.Equals(_state, "Stopped", StringComparison.Ordinal))
            {
                AppendRunnerLogLocked(
                    StrategyLogLevel.Information,
                    null,
                    $"Scanner runner '{_entry.Id}' stopped.");
            }
        }
    }

    public void OnQuote(QuoteTick quote)
    {
        ArgumentNullException.ThrowIfNull(quote);

        lock (_gate)
        {
            if (_disposed || !string.Equals(_state, "Running", StringComparison.Ordinal))
            {
                return;
            }

            _totalQuotesProcessed++;
            var symState = GetOrCreateSymbolStateLocked(quote.InstrumentId, ToUnixMs(quote.ReceiveTimestamp));
            symState.LatestQuote = quote;
            symState.UpdatedAtMs = ToUnixMs(quote.ReceiveTimestamp);
            _dirtySymbols.Add(quote.InstrumentId);

            if (_isSimMode && _matcher is not null)
            {
                var fillEvents = _matcher.OnQuote(quote);
                foreach (var evt in fillEvents)
                {
                    RecordOrderEventEffectsLocked(evt);
                    _pendingStrategyOrderEvents.Enqueue(evt);
                }

                DrainPendingOrderEventsLocked();
            }
            else if (_livePositions.TryGetValue(quote.InstrumentId, out var livePos)
                && ScannerSimulatedMatcher.TryComputeDecimalUnrealizedPnL(
                    livePos.NetQuantity,
                    livePos.AvgEntryPrice,
                    ResolvePointValue(quote.InstrumentId),
                    quote,
                    out var liveUnrealized))
            {
                livePos.UnrealizedPnL = liveUnrealized;
            }

            if (!string.Equals(_state, "Running", StringComparison.Ordinal))
            {
                return;
            }

            ExecuteIsolated("OnQuote", quote.InstrumentId, () => _strategy.OnQuote(quote.InstrumentId, quote));
            DrainPendingOrderEventsLocked();
        }
    }

    public void OnTrade(TradeTick trade)
    {
        ArgumentNullException.ThrowIfNull(trade);

        lock (_gate)
        {
            if (_disposed || !string.Equals(_state, "Running", StringComparison.Ordinal))
            {
                return;
            }

            _totalTradesProcessed++;
            var symState = GetOrCreateSymbolStateLocked(trade.InstrumentId, ToUnixMs(trade.ReceiveTimestamp));
            symState.LatestTrade = trade;
            symState.UpdatedAtMs = ToUnixMs(trade.ReceiveTimestamp);
            _dirtySymbols.Add(trade.InstrumentId);

            ExecuteIsolated("OnTrade", trade.InstrumentId, () => _strategy.OnTrade(trade.InstrumentId, trade));
            DrainPendingOrderEventsLocked();
        }
    }

    public void OnOrderEvent(OrderEvent orderEvent)
    {
        ArgumentNullException.ThrowIfNull(orderEvent);

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            RecordOrderEventEffectsLocked(orderEvent);
            if (!string.Equals(_state, "Running", StringComparison.Ordinal))
            {
                return;
            }

            ExecuteIsolated("OnOrderEvent", orderEvent.Order.InstrumentId, () => _strategy.OnOrderEvent(orderEvent));
            DrainPendingOrderEventsLocked();
        }
    }

    public void OnTimerTick(UtcNanoseconds now)
    {
        lock (_gate)
        {
            if (_disposed || !string.Equals(_state, "Running", StringComparison.Ordinal))
            {
                return;
            }

            ExecuteIsolated("OnTimer", null, () => _strategy.OnTimer(now));
            DrainPendingOrderEventsLocked();
        }
    }

    public void TriggerFlatten()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            var wasRunning = string.Equals(_state, "Running", StringComparison.Ordinal);
            var alreadyIssued = _flattenIssued;
            _flattened = true;
            _flattenIssued = true;
            _state = "Stopped";
            var now = new UtcNanoseconds(_clock.UtcNowNs);

            if (_isSimMode && _matcher is not null)
            {
                var canceledEvents = _matcher.CancelAll(now);
                foreach (var evt in canceledEvents)
                {
                    RecordOrderEventEffectsLocked(evt);
                }

                var flattenEvents = _matcher.FlattenPositions(
                    now,
                    new StrategyId(_entry.StrategyId),
                    ParseAccountIdOrNull(),
                    ResolveFallbackPriceLocked);
                foreach (var evt in flattenEvents)
                {
                    RecordOrderEventEffectsLocked(evt);
                }
            }
            else
            {
                CancelAllLiveWorkingOrdersLocked();
                if (!alreadyIssued)
                {
                    EmitLiveFlatteningOrdersLocked();
                }
            }

            if (wasRunning)
            {
                InvokeOnStopLocked(faultOnException: false);
            }

            AppendRunnerLogLocked(
                StrategyLogLevel.Warning,
                null,
                $"Flatten triggered for scanner runner '{_entry.Id}': working orders canceled, open positions flattened, submissions blocked.");
        }
    }

    public ScannerRunnerSnapshotDto CaptureSnapshot()
    {
        lock (_gate)
        {
            var rows = new List<ScannerRowSnapshotDto>(_universe.Count);
            foreach (var symbol in _universe)
            {
                if (_symbols.TryGetValue(symbol, out var symState))
                {
                    rows.Add(BuildRowSnapshotLocked(symState));
                }
            }

            return new ScannerRunnerSnapshotDto
            {
                EntryId = _entry.Id,
                StrategyId = _entry.StrategyId,
                ExecutionMode = ExecutionMode,
                State = _state,
                LastError = _lastError,
                Kpi = BuildKpiLocked(),
                Columns = _columns.ToList(),
                Rows = rows,
                RecentLogs = _runnerLogs.ToArray(),
                CapturedAtMs = NowMs(),
            };
        }
    }

    public IReadOnlyList<ScannerRowSnapshotDto> ConsumeDirtyRows()
    {
        lock (_gate)
        {
            if (_dirtySymbols.Count == 0)
            {
                return [];
            }

            var rows = new List<ScannerRowSnapshotDto>(_dirtySymbols.Count);
            foreach (var symbol in _universe)
            {
                if (_dirtySymbols.Remove(symbol) && _symbols.TryGetValue(symbol, out var symState))
                {
                    rows.Add(BuildRowSnapshotLocked(symState));
                }
            }

            // Include any symbol received outside initial universe
            foreach (var extra in _dirtySymbols)
            {
                if (_symbols.TryGetValue(extra, out var symState))
                {
                    rows.Add(BuildRowSnapshotLocked(symState));
                }
            }

            _dirtySymbols.Clear();
            return rows;
        }
    }

    public ScannerStreamPatchDto ConsumeStreamPatch()
    {
        lock (_gate)
        {
            var updatedRows = ConsumeDirtyRows();
            var logs = _pendingStreamLogs.Drain();

            return new ScannerStreamPatchDto
            {
                EntryId = _entry.Id,
                State = _state,
                LastError = _lastError,
                Kpi = BuildKpiLocked(),
                UpdatedRows = updatedRows,
                Logs = logs,
                TimestampMs = NowMs(),
            };
        }
    }

    public ScannerSymbolDetailDto? GetSymbolDetail(string symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return null;
        }

        lock (_gate)
        {
            if (!_symbolLookup.TryGetValue(symbol.Trim(), out var id)
                || !_symbols.TryGetValue(id, out var symState))
            {
                return null;
            }

            var bids = ExtractDepthLevels(symState.LatestQuote, isBid: true);
            var asks = ExtractDepthLevels(symState.LatestQuote, isBid: false);
            var workingOrders = GetWorkingOrdersLocked(id)
                .Select(ToOrderSnapshot)
                .ToList();

            return new ScannerSymbolDetailDto
            {
                Symbol = symState.Symbol.Value,
                NearLeg = symState.NearLeg,
                FarLeg = symState.FarLeg,
                Bids = bids,
                Asks = asks,
                LastPrice = symState.LatestTrade?.Price.Value,
                LastQty = symState.LatestTrade?.Quantity.Value,
                Position = GetPositionLocked(id),
                WorkingOrders = workingOrders,
                RecentFills = symState.RecentFills.ToArray(),
                Events = symState.Events.ToArray(),
                UpdatedAtMs = symState.UpdatedAtMs,
            };
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (string.Equals(_state, "Running", StringComparison.Ordinal))
            {
                _state = "Stopped";
                InvokeOnStopLocked(faultOnException: false);
            }

            _disposed = true;
        }
    }

    private string SubmitOrderFromStrategyLocked(
        InstrumentId instrumentId,
        OrderSide side,
        decimal price,
        int quantity,
        TimeInForce tif,
        bool isSpread,
        string? tag)
    {
        var clientOrderId = CompactClientOrderIdGenerator.Next('S');
        var now = new UtcNanoseconds(_clock.UtcNowNs);

        if (_flattened || !string.Equals(_state, "Running", StringComparison.Ordinal))
        {
            AppendRunnerLogLocked(
                StrategyLogLevel.Warning,
                instrumentId,
                $"Order {clientOrderId} blocked because runner '{_entry.Id}' is {_state} (flattened={_flattened}).");
            return clientOrderId.Value;
        }

        if (quantity <= 0)
        {
            DenyStrategyOrderLocked(instrumentId, clientOrderId, side, price, quantity, tif, null, "Order quantity must be positive.", now);
            return clientOrderId.Value;
        }

        OrderSpreadLeg? secondLeg = null;
        if (isSpread)
        {
            if (!CalendarSpreadSymbol.TryParse(instrumentId, out var parsedSpread, out var parseError))
            {
                DenyStrategyOrderLocked(instrumentId, clientOrderId, side, price, quantity, tif, null, parseError, now);
                return clientOrderId.Value;
            }

            if (side is not (OrderSide.Buy or OrderSide.Sell))
            {
                DenyStrategyOrderLocked(instrumentId, clientOrderId, side, price, quantity, tif, null, "Order side must be Buy or Sell.", now);
                return clientOrderId.Value;
            }

            if (tif is not (TimeInForce.Day or TimeInForce.ImmediateOrCancel))
            {
                DenyStrategyOrderLocked(
                    instrumentId,
                    clientOrderId,
                    side,
                    price,
                    quantity,
                    tif,
                    null,
                    "Calendar spread orders only support Day (ROD) or ImmediateOrCancel (IOC) time in force.",
                    now);
                return clientOrderId.Value;
            }

            var secondSide = side == OrderSide.Buy ? OrderSide.Sell : OrderSide.Buy;
            secondLeg = new OrderSpreadLeg(parsedSpread!.FarLeg, secondSide);
        }

        Dictionary<string, string>? tags = null;
        if (!string.IsNullOrWhiteSpace(tag))
        {
            tags = new Dictionary<string, string>(StringComparer.Ordinal) { ["tag"] = tag.Trim() };
        }

        var request = new OrderRequest
        {
            InstrumentId = instrumentId,
            Side = side,
            OrderType = OrderType.Limit,
            Quantity = new Quantity(quantity),
            LimitPrice = new Price(price),
            TimeInForce = tif,
            StrategyId = new StrategyId(_entry.StrategyId),
            AccountId = ParseAccountIdOrNull(),
            ClientOrderId = clientOrderId,
            SecondLeg = secondLeg,
            Tags = tags,
        };

        try
        {
            OrderRequestValidation.ValidateShape(request);
        }
        catch (ArgumentException ex)
        {
            DenyStrategyOrderLocked(instrumentId, clientOrderId, side, price, quantity, tif, secondLeg, ex.Message, now);
            return clientOrderId.Value;
        }

        var riskViolation = CheckRiskLimitsLocked(instrumentId, side, quantity, now.Value);
        if (riskViolation is not null)
        {
            DenyStrategyOrderLocked(instrumentId, clientOrderId, side, price, quantity, tif, secondLeg, riskViolation, now);
            return clientOrderId.Value;
        }

        _orderSubmissionTimestampsNs.Enqueue(now.Value);

        if (_isSimMode && _matcher is not null)
        {
            var evt = _matcher.SubmitOrder(request, now);
            RecordOrderEventEffectsLocked(evt);
            _pendingStrategyOrderEvents.Enqueue(evt);
            return clientOrderId.Value;
        }

        if (_liveOrderSubmitter is null)
        {
            DenyStrategyOrderLocked(
                instrumentId,
                clientOrderId,
                side,
                price,
                quantity,
                tif,
                secondLeg,
                "Live order submitter is not wired.",
                now);
            return clientOrderId.Value;
        }

        var pendingOrder = new Order
        {
            OrderId = new OrderId(string.Create(CultureInfo.InvariantCulture, $"LIVE-{clientOrderId.Value}")),
            ClientOrderId = clientOrderId,
            InstrumentId = request.InstrumentId,
            Side = request.Side,
            OrderType = request.OrderType,
            OriginalQuantity = request.Quantity,
            FilledQuantity = Quantity.Zero,
            LeavesQuantity = request.Quantity,
            ClosedQuantity = Quantity.Zero,
            LimitPrice = request.LimitPrice,
            TimeInForce = request.TimeInForce,
            Status = OrderStatus.PendingSubmit,
            StrategyId = request.StrategyId,
            AccountId = request.AccountId,
            CreatedTimestamp = now,
            UpdatedTimestamp = now,
            SecondLeg = request.SecondLeg,
            Tags = request.Tags,
        };

        _liveWorkingOrders[clientOrderId.Value] = pendingOrder;
        var syncEvents = new HashSet<string>(StringComparer.Ordinal);
        _syncOrderEventClientIds = syncEvents;
        string returnedId;
        try
        {
            returnedId = _liveOrderSubmitter(request);
        }
        catch
        {
            _liveWorkingOrders.Remove(clientOrderId.Value);
            throw;
        }
        finally
        {
            _syncOrderEventClientIds = null;
        }

        var effectiveId = string.IsNullOrWhiteSpace(returnedId) ? clientOrderId.Value : returnedId.Trim();
        var effectiveClientOrderId = new ClientOrderId(effectiveId);
        if (!string.Equals(effectiveId, clientOrderId.Value, StringComparison.Ordinal))
        {
            if (_liveWorkingOrders.TryGetValue(clientOrderId.Value, out var existing)
                && ReferenceEquals(existing, pendingOrder))
            {
                _liveWorkingOrders.Remove(clientOrderId.Value);
            }

            if (!syncEvents.Contains(effectiveId) && !_liveWorkingOrders.ContainsKey(effectiveId))
            {
                _liveWorkingOrders[effectiveId] = pendingOrder with
                {
                    OrderId = new OrderId(string.Create(CultureInfo.InvariantCulture, $"LIVE-{effectiveId}")),
                    ClientOrderId = effectiveClientOrderId,
                };
            }
        }

        _dirtySymbols.Add(instrumentId);
        AppendSymbolEventLocked(
            instrumentId,
            StrategyLogLevel.Information,
            string.Create(
                CultureInfo.InvariantCulture,
                $"Live order submitted: {effectiveClientOrderId} {side} {quantity} @ {price} ({tif})."));
        return effectiveClientOrderId.Value;
    }

    private void CancelOrderFromStrategyLocked(string clientOrderId)
    {
        if (string.IsNullOrWhiteSpace(clientOrderId))
        {
            return;
        }

        var now = new UtcNanoseconds(_clock.UtcNowNs);
        if (_isSimMode && _matcher is not null)
        {
            var evt = _matcher.CancelOrder(clientOrderId, now);
            if (evt is not null)
            {
                RecordOrderEventEffectsLocked(evt);
                _pendingStrategyOrderEvents.Enqueue(evt);
            }

            return;
        }

        _liveOrderCanceler?.Invoke(clientOrderId.Trim());
    }

    private string? CheckRiskLimitsLocked(InstrumentId symbol, OrderSide side, int quantity, long nowNs)
    {
        var limits = _entry.RiskLimits ?? new ScannerRiskLimitsDto();

        if (limits.MaxWorkingOrders > 0)
        {
            var workingCount = GetAllWorkingOrdersLocked().Count;
            if (workingCount >= limits.MaxWorkingOrders)
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"Risk limit exceeded: MaxWorkingOrders ({workingCount}/{limits.MaxWorkingOrders}).");
            }
        }

        if (limits.MaxTotalOpenLots > 0)
        {
            var positions = GetAllPositionsLocked();
            var allWorking = GetAllWorkingOrdersLocked();
            var exposureBySymbol = new Dictionary<InstrumentId, (int NetQty, int BuyLeaves, int SellLeaves)>();

            foreach (var (posSym, pos) in positions)
            {
                if (pos.NetQuantity != 0)
                {
                    exposureBySymbol[posSym] = (pos.NetQuantity, 0, 0);
                }
            }

            foreach (var w in allWorking)
            {
                var leaves = (int)Math.Truncate(w.LeavesQuantity.Value);
                if (leaves <= 0)
                {
                    continue;
                }

                exposureBySymbol.TryGetValue(w.InstrumentId, out var current);
                exposureBySymbol[w.InstrumentId] = w.Side == OrderSide.Buy
                    ? (current.NetQty, current.BuyLeaves + leaves, current.SellLeaves)
                    : (current.NetQty, current.BuyLeaves, current.SellLeaves + leaves);
            }

            exposureBySymbol.TryGetValue(symbol, out var targetBefore);
            var isStrictlyReducing =
                (targetBefore.NetQty > 0 && side == OrderSide.Sell && targetBefore.SellLeaves + quantity <= targetBefore.NetQty)
                || (targetBefore.NetQty < 0 && side == OrderSide.Buy && targetBefore.BuyLeaves + quantity <= -targetBefore.NetQty);

            exposureBySymbol[symbol] = side == OrderSide.Buy
                ? (targetBefore.NetQty, targetBefore.BuyLeaves + quantity, targetBefore.SellLeaves)
                : (targetBefore.NetQty, targetBefore.BuyLeaves, targetBefore.SellLeaves + quantity);

            var projectedTotalLots = 0;
            foreach (var entry in exposureBySymbol.Values)
            {
                var worstBuy = Math.Abs(entry.NetQty + entry.BuyLeaves);
                var worstSell = Math.Abs(entry.NetQty - entry.SellLeaves);
                projectedTotalLots += Math.Max(worstBuy, worstSell);
            }

            if (!isStrictlyReducing && projectedTotalLots > limits.MaxTotalOpenLots)
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"Risk limit exceeded: MaxTotalOpenLots (projected {projectedTotalLots} > {limits.MaxTotalOpenLots}).");
            }
        }

        if (limits.MaxOrdersPerSecond > 0)
        {
            var windowStart = nowNs - OneSecondNs;
            while (_orderSubmissionTimestampsNs.Count > 0 && _orderSubmissionTimestampsNs.Peek() <= windowStart)
            {
                _orderSubmissionTimestampsNs.Dequeue();
            }

            if (_orderSubmissionTimestampsNs.Count >= limits.MaxOrdersPerSecond)
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"Risk limit exceeded: MaxOrdersPerSecond ({_orderSubmissionTimestampsNs.Count}/{limits.MaxOrdersPerSecond}).");
            }
        }

        if (limits.MaxDailyLossTwd > 0m)
        {
            var totalPnL = ComputeTotalPnLLocked();
            if (totalPnL <= -limits.MaxDailyLossTwd)
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"Risk limit exceeded: MaxDailyLossTwd (TotalPnL {totalPnL:0.##} <= -{limits.MaxDailyLossTwd:0.##}).");
            }
        }

        return null;
    }

    private void DenyStrategyOrderLocked(
        InstrumentId instrumentId,
        ClientOrderId clientOrderId,
        OrderSide side,
        decimal price,
        int quantity,
        TimeInForce tif,
        OrderSpreadLeg? secondLeg,
        string reason,
        UtcNanoseconds now)
    {
        var safeQty = quantity > 0 ? quantity : 1;
        var deniedOrder = new Order
        {
            OrderId = new OrderId(string.Create(CultureInfo.InvariantCulture, $"DENY-{++_syntheticEventSeq}")),
            ClientOrderId = clientOrderId,
            InstrumentId = instrumentId,
            Side = side,
            OrderType = OrderType.Limit,
            OriginalQuantity = new Quantity(safeQty),
            FilledQuantity = Quantity.Zero,
            LeavesQuantity = Quantity.Zero,
            ClosedQuantity = new Quantity(safeQty),
            LimitPrice = new Price(price),
            TimeInForce = tif,
            Status = OrderStatus.Denied,
            StrategyId = new StrategyId(_entry.StrategyId),
            AccountId = ParseAccountIdOrNull(),
            CreatedTimestamp = now,
            UpdatedTimestamp = now,
            RejectReason = reason,
            SecondLeg = secondLeg,
        };
        var deniedEvent = new OrderEvent
        {
            Envelope = new EventEnvelope
            {
                EventId = EventId.New(),
                SequenceNumber = _syntheticEventSeq,
                EventTimestampNs = now.Value,
                ReceiveTimestampNs = now.Value,
                Source = "scanner-risk-gate",
            },
            Kind = OrderEventKind.Rejected,
            Order = deniedOrder,
            Reason = reason,
        };
        RecordOrderEventEffectsLocked(deniedEvent);
        _pendingStrategyOrderEvents.Enqueue(deniedEvent);
    }

    private void RecordOrderEventEffectsLocked(OrderEvent orderEvent)
    {
        var order = orderEvent.Order;
        var symbol = order.InstrumentId;
        var tsMs = ToUnixMs(order.UpdatedTimestamp);
        var symState = GetOrCreateSymbolStateLocked(symbol, tsMs);
        symState.UpdatedAtMs = tsMs;
        _dirtySymbols.Add(symbol);

        var isDuplicateLiveFill = false;
        if (!_isSimMode)
        {
            _syncOrderEventClientIds?.Add(order.ClientOrderId.Value);

            if (IsWorkingStatus(order.Status))
            {
                _liveWorkingOrders[order.ClientOrderId.Value] = order;
            }
            else
            {
                _liveWorkingOrders.Remove(order.ClientOrderId.Value);
            }

            if (orderEvent.Fill is { } liveFill)
            {
                if (!_appliedLiveFillIds.Add(liveFill.FillId.Value))
                {
                    isDuplicateLiveFill = true;
                }
                else
                {
                    if (!_livePositions.TryGetValue(symbol, out var livePos))
                    {
                        livePos = new LivePositionState();
                        _livePositions[symbol] = livePos;
                    }

                    var pointValue = ResolvePointValue(symbol);
                    var netQty = livePos.NetQuantity;
                    var avgEntry = livePos.AvgEntryPrice;
                    var realized = livePos.RealizedPnL;
                    ScannerSimulatedMatcher.ApplyDecimalFill(
                        ref netQty,
                        ref avgEntry,
                        ref realized,
                        liveFill.Side,
                        (int)Math.Truncate(liveFill.Quantity.Value),
                        liveFill.Price.Value,
                        pointValue,
                        liveFill.Commission.Value);
                    livePos.NetQuantity = netQty;
                    livePos.AvgEntryPrice = avgEntry;
                    livePos.RealizedPnL = realized;
                    if (ScannerSimulatedMatcher.TryComputeDecimalUnrealizedPnL(
                            livePos.NetQuantity,
                            livePos.AvgEntryPrice,
                            pointValue,
                            symState.LatestQuote,
                            out var liveUnrealized))
                    {
                        livePos.UnrealizedPnL = liveUnrealized;
                    }
                }
            }
        }

        if (orderEvent.Fill is { } fill && !isDuplicateLiveFill)
        {
            symState.RecentFills.Add(new ScannerFillSnapshotDto
            {
                FillId = fill.FillId.Value,
                OrderId = fill.OrderId.Value,
                ClientOrderId = order.ClientOrderId.Value,
                Symbol = symbol.Value,
                Side = fill.Side.ToString(),
                Price = fill.Price.Value,
                Quantity = fill.Quantity.Value,
                Commission = fill.Commission.Value,
                TimestampMs = ToUnixMs(fill.ReceiveTimestamp),
            });
        }

        var logLevel = orderEvent.Kind is OrderEventKind.Rejected or OrderEventKind.CancelRejected
            ? StrategyLogLevel.Warning
            : StrategyLogLevel.Information;
        var summary = string.IsNullOrWhiteSpace(orderEvent.Reason)
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"Order {order.ClientOrderId} {order.Side} {order.OriginalQuantity.Value:0.####} -> {order.Status}")
            : string.Create(
                CultureInfo.InvariantCulture,
                $"Order {order.ClientOrderId} {order.Side} {order.OriginalQuantity.Value:0.####} -> {order.Status}: {orderEvent.Reason}");
        AppendSymbolEventLocked(symbol, logLevel, summary);
    }

    private void DrainPendingOrderEventsLocked()
    {
        var iterations = 0;
        while (_pendingStrategyOrderEvents.Count > 0 && string.Equals(_state, "Running", StringComparison.Ordinal))
        {
            if (iterations >= MaxOrderEventDrainIterations)
            {
                HandleStrategyFaultLocked(
                    "OnOrderEvent",
                    null,
                    new InvalidOperationException(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"Re-entrant order-event drain exceeded {MaxOrderEventDrainIterations} iterations.")));
                break;
            }

            iterations++;
            var evt = _pendingStrategyOrderEvents.Dequeue();
            ExecuteIsolated("OnOrderEvent", evt.Order.InstrumentId, () => _strategy.OnOrderEvent(evt));
        }

        if (!string.Equals(_state, "Running", StringComparison.Ordinal))
        {
            _pendingStrategyOrderEvents.Clear();
        }
    }

    private void ExecuteIsolated(string callbackName, InstrumentId? symbol, Action callback)
    {
        var startTicks = Stopwatch.GetTimestamp();
        try
        {
            callback();
        }
#pragma warning disable CA1031 // Fault isolation intentionally catches any unhandled strategy callback exception (REQ014_AC06).
        catch (Exception ex)
#pragma warning restore CA1031
        {
            HandleStrategyFaultLocked(callbackName, symbol, ex);
        }
        finally
        {
            var elapsedMicros = (Stopwatch.GetTimestamp() - startTicks) * 1_000_000.0 / Stopwatch.Frequency;
            _callbackCount++;
            _totalCallbackMicros += elapsedMicros;
        }
    }

    private void HandleStrategyFaultLocked(string callbackName, InstrumentId? symbol, Exception ex)
    {
        _state = "Faulted";
        _lastError = $"{callbackName}: {ex.Message}";
        _pendingStrategyOrderEvents.Clear();

        if (symbol is { } sym)
        {
            var symState = GetOrCreateSymbolStateLocked(sym, NowMs());
            symState.SignalState = ScannerSignalState.Faulted;
            symState.SignalReason = ex.Message;
            symState.UpdatedAtMs = NowMs();
            _dirtySymbols.Add(sym);
        }

        var now = new UtcNanoseconds(_clock.UtcNowNs);
        if (_isSimMode && _matcher is not null)
        {
            var canceled = _matcher.CancelAll(now);
            foreach (var evt in canceled)
            {
                RecordOrderEventEffectsLocked(evt);
            }
        }
        else
        {
            CancelAllLiveWorkingOrdersLocked();
        }

        var errorMessage = $"Strategy '{_entry.StrategyId}' faulted in {callbackName}: {ex.Message}";
        AppendRunnerLogLocked(StrategyLogLevel.Error, symbol, errorMessage);
    }

    private void InvokeOnStopLocked(bool faultOnException)
    {
        var startTicks = Stopwatch.GetTimestamp();
        try
        {
            _strategy.OnStop();
        }
#pragma warning disable CA1031 // OnStop must not crash the host during shutdown or flatten.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            if (faultOnException)
            {
                HandleStrategyFaultLocked("OnStop", null, ex);
            }
            else
            {
                _lastError ??= $"OnStop: {ex.Message}";
                AppendRunnerLogLocked(StrategyLogLevel.Error, null, $"Strategy '{_entry.StrategyId}' threw during OnStop: {ex.Message}");
            }
        }
        finally
        {
            var elapsedMicros = (Stopwatch.GetTimestamp() - startTicks) * 1_000_000.0 / Stopwatch.Frequency;
            _callbackCount++;
            _totalCallbackMicros += elapsedMicros;
        }
    }

    private void CancelAllLiveWorkingOrdersLocked()
    {
        if (_liveWorkingOrders.Count == 0)
        {
            return;
        }

        var workingIds = _liveWorkingOrders.Keys.ToList();
        foreach (var clientOrderId in workingIds)
        {
            if (_liveWorkingOrders.TryGetValue(clientOrderId, out var ord))
            {
                _dirtySymbols.Add(ord.InstrumentId);
            }

            try
            {
                _liveOrderCanceler?.Invoke(clientOrderId);
            }
#pragma warning disable CA1031 // Best-effort cancel across all working orders during flatten/fault.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                AppendRunnerLogLocked(
                    StrategyLogLevel.Error,
                    null,
                    $"Failed to cancel live order '{clientOrderId}': {ex.Message}");
            }
        }

        _liveWorkingOrders.Clear();
    }

    private void EmitLiveFlatteningOrdersLocked()
    {
        if (_liveOrderSubmitter is null)
        {
            return;
        }

        foreach (var (symbol, pos) in _livePositions)
        {
            if (pos.NetQuantity == 0)
            {
                continue;
            }

            var closingSide = pos.NetQuantity > 0 ? OrderSide.Sell : OrderSide.Buy;
            var qty = Math.Abs(pos.NetQuantity);
            var price = ResolveLiveFlattenPriceLocked(symbol, closingSide, pos.AvgEntryPrice);
            OrderSpreadLeg? secondLeg = null;
            if (CalendarSpreadSymbol.TryParse(symbol, out var spread, out _))
            {
                secondLeg = new OrderSpreadLeg(
                    spread!.FarLeg,
                    closingSide == OrderSide.Buy ? OrderSide.Sell : OrderSide.Buy);
            }

            var request = new OrderRequest
            {
                InstrumentId = symbol,
                Side = closingSide,
                OrderType = OrderType.Limit,
                Quantity = new Quantity(qty),
                LimitPrice = new Price(price),
                TimeInForce = TimeInForce.ImmediateOrCancel,
                StrategyId = new StrategyId(_entry.StrategyId),
                AccountId = ParseAccountIdOrNull(),
                ClientOrderId = CompactClientOrderIdGenerator.Next('F'),
                SecondLeg = secondLeg,
                Tags = new Dictionary<string, string>(StringComparer.Ordinal) { ["tag"] = "flatten" },
            };

            try
            {
                _liveOrderSubmitter(request);
                _dirtySymbols.Add(symbol);
            }
#pragma warning disable CA1031 // Best-effort flatten across all open live positions.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                AppendRunnerLogLocked(
                    StrategyLogLevel.Error,
                    symbol,
                    $"Failed to submit live flatten order for '{symbol}': {ex.Message}");
            }
        }
    }

    private decimal ResolveLiveFlattenPriceLocked(InstrumentId symbol, OrderSide closingSide, decimal avgEntryPrice)
    {
        if (_symbols.TryGetValue(symbol, out var symState) && symState.LatestQuote is { } q)
        {
            if (closingSide == OrderSide.Sell && q.BidSize.Value > 0m)
            {
                return q.BidPrice.Value;
            }

            if (closingSide == OrderSide.Buy && q.AskSize.Value > 0m)
            {
                return q.AskPrice.Value;
            }
        }

        return ResolveFallbackPriceLocked(symbol) ?? avgEntryPrice;
    }

    private decimal? ResolveFallbackPriceLocked(InstrumentId symbol)
    {
        return _symbols.TryGetValue(symbol, out var symState) && symState.LatestTrade is { } trade
            ? trade.Price.Value
            : null;
    }

    private ScannerKpiSummaryDto BuildKpiLocked()
    {
        var activeSignals = 0;
        var faultedSymbols = 0;
        foreach (var symState in _symbols.Values)
        {
            if (symState.SignalState is ScannerSignalState.Triggered or ScannerSignalState.Working)
            {
                activeSignals++;
            }

            if (symState.SignalState == ScannerSignalState.Faulted)
            {
                faultedSymbols++;
            }
        }

        var workingOrders = GetAllWorkingOrdersLocked().Count;
        var positions = GetAllPositionsLocked();
        var openPositions = 0;
        var totalOpenLots = 0;
        var realizedPnL = 0m;
        var unrealizedPnL = 0m;
        foreach (var pos in positions.Values)
        {
            if (pos.NetQuantity != 0)
            {
                openPositions++;
                totalOpenLots += Math.Abs(pos.NetQuantity);
            }

            realizedPnL += pos.RealizedPnL;
            unrealizedPnL += pos.UnrealizedPnL;
        }

        return new ScannerKpiSummaryDto
        {
            MonitoredSymbols = _universe.Count,
            ActiveSignals = activeSignals,
            WorkingOrders = workingOrders,
            OpenPositions = openPositions,
            TotalOpenLots = totalOpenLots,
            FaultedSymbols = faultedSymbols,
            RealizedPnL = realizedPnL,
            UnrealizedPnL = unrealizedPnL,
            TotalQuotesProcessed = _totalQuotesProcessed,
            TotalTradesProcessed = _totalTradesProcessed,
            AvgCallbackMicros = _callbackCount > 0 ? _totalCallbackMicros / _callbackCount : 0d,
        };
    }

    private decimal ComputeTotalPnLLocked()
    {
        var total = 0m;
        foreach (var pos in GetAllPositionsLocked().Values)
        {
            total += pos.RealizedPnL + pos.UnrealizedPnL;
        }

        return total;
    }

    private ScannerRowSnapshotDto BuildRowSnapshotLocked(SymbolRuntimeState symState)
    {
        var pos = GetPositionLocked(symState.Symbol);
        var workingCount = GetWorkingOrdersLocked(symState.Symbol).Count;
        var quote = symState.LatestQuote;
        var trade = symState.LatestTrade;
        decimal? spreadWidth = quote is not null ? quote.AskPrice.Value - quote.BidPrice.Value : null;

        return new ScannerRowSnapshotDto
        {
            Symbol = symState.Symbol.Value,
            NearLeg = symState.NearLeg,
            FarLeg = symState.FarLeg,
            Bid1 = quote?.BidPrice.Value,
            Bid1Qty = quote?.BidSize.Value,
            Ask1 = quote?.AskPrice.Value,
            Ask1Qty = quote?.AskSize.Value,
            LastPrice = trade?.Price.Value,
            LastQty = trade?.Quantity.Value,
            SpreadWidth = spreadWidth,
            SignalState = symState.SignalState.ToString(),
            SignalReason = symState.SignalReason,
            PositionQty = pos.NetQuantity,
            AvgEntryPrice = pos.AvgEntryPrice,
            WorkingOrderCount = workingCount,
            RealizedPnL = pos.RealizedPnL,
            UnrealizedPnL = pos.UnrealizedPnL,
            CustomColumns = new Dictionary<string, string>(symState.CustomColumns, StringComparer.Ordinal),
            UpdatedAtMs = symState.UpdatedAtMs,
        };
    }

    private ScannerSymbolPosition GetPositionLocked(InstrumentId symbol)
    {
        if (_isSimMode && _matcher is not null)
        {
            return _matcher.GetPosition(symbol);
        }

        return _livePositions.TryGetValue(symbol, out var live)
            ? new ScannerSymbolPosition(live.NetQuantity, live.AvgEntryPrice, live.RealizedPnL, live.UnrealizedPnL)
            : ScannerSymbolPosition.Flat;
    }

    private IReadOnlyDictionary<InstrumentId, ScannerSymbolPosition> GetAllPositionsLocked()
    {
        if (_isSimMode && _matcher is not null)
        {
            return _matcher.GetAllPositions();
        }

        var result = new Dictionary<InstrumentId, ScannerSymbolPosition>(_livePositions.Count);
        foreach (var (symbol, live) in _livePositions)
        {
            result[symbol] = new ScannerSymbolPosition(live.NetQuantity, live.AvgEntryPrice, live.RealizedPnL, live.UnrealizedPnL);
        }

        return result;
    }

    private IReadOnlyList<Order> GetWorkingOrdersLocked(InstrumentId symbol)
    {
        if (_isSimMode && _matcher is not null)
        {
            return _matcher.GetWorkingOrders(symbol);
        }

        return _liveWorkingOrders.Values.Where(o => o.InstrumentId == symbol).ToList();
    }

    private IReadOnlyList<Order> GetAllWorkingOrdersLocked()
    {
        if (_isSimMode && _matcher is not null)
        {
            return _matcher.GetAllWorkingOrders();
        }

        return _liveWorkingOrders.Values.ToList();
    }

    private SymbolRuntimeState GetOrCreateSymbolStateLocked(InstrumentId symbol, long nowMs)
    {
        if (_symbols.TryGetValue(symbol, out var existing))
        {
            return existing;
        }

        var created = CreateSymbolState(symbol, nowMs);
        _symbols[symbol] = created;
        _symbolLookup[symbol.Value] = symbol;
        _universe.Add(symbol);
        return created;
    }

    private static SymbolRuntimeState CreateSymbolState(InstrumentId symbol, long nowMs)
    {
        string? nearLeg = null;
        string? farLeg = null;
        if (CalendarSpreadSymbol.TryParse(symbol, out var spread, out _))
        {
            nearLeg = spread!.NearLeg.Value;
            farLeg = spread.FarLeg.Value;
        }

        return new SymbolRuntimeState(symbol, nearLeg, farLeg, nowMs);
    }

    private void AppendSymbolEventLocked(InstrumentId symbol, StrategyLogLevel level, string message)
    {
        var nowMs = NowMs();
        var symState = GetOrCreateSymbolStateLocked(symbol, nowMs);
        var entry = new ScannerLogEntryDto(nowMs, level.ToString(), symbol.Value, message);
        symState.Events.Add(entry);
        _runnerLogs.Add(entry);
        _pendingStreamLogs.Add(entry);
        WriteToRuntimeSink(level, message);
    }

    private void AppendRunnerLogLocked(StrategyLogLevel level, InstrumentId? symbol, string message)
    {
        var nowMs = NowMs();
        var entry = new ScannerLogEntryDto(nowMs, level.ToString(), symbol?.Value, message);
        if (symbol is { } sym)
        {
            var symState = GetOrCreateSymbolStateLocked(sym, nowMs);
            symState.Events.Add(entry);
        }

        _runnerLogs.Add(entry);
        _pendingStreamLogs.Add(entry);
        WriteToRuntimeSink(level, message);
    }

    private void WriteToRuntimeSink(StrategyLogLevel level, string message)
    {
        if (_logSink is null || string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        var runtimeLevel = level switch
        {
            StrategyLogLevel.Debug => RuntimeLogLevel.Debug,
            StrategyLogLevel.Warning => RuntimeLogLevel.Warn,
            StrategyLogLevel.Error => RuntimeLogLevel.Error,
            _ => RuntimeLogLevel.Info,
        };
        _logSink.Append(RuntimeLogCategory.Strategy, runtimeLevel, $"ScannerRunner:{_entry.Id}", message);
    }

    private decimal ResolvePointValue(InstrumentId symbol)
    {
        var resolved = _pointValueResolver?.Invoke(symbol) ?? 0m;
        return resolved > 0m ? resolved : _entry.PointValueTwd;
    }

    private AccountId? ParseAccountIdOrNull() =>
        string.IsNullOrWhiteSpace(_entry.AccountId) ? null : new AccountId(_entry.AccountId.Trim());

    private long NowMs() => _clock.UtcNowNs / 1_000_000L;

    private static long ToUnixMs(UtcNanoseconds ts) => ts.Value / 1_000_000L;

    private static bool IsWorkingStatus(OrderStatus status) => status is
        OrderStatus.Initialized
        or OrderStatus.Submitted
        or OrderStatus.PendingSubmit
        or OrderStatus.Accepted
        or OrderStatus.PartiallyFilled
        or OrderStatus.PendingCancel
        or OrderStatus.PendingUpdate;

    private static IReadOnlyList<ScannerOrderBookLevelDto> ExtractDepthLevels(QuoteTick? quote, bool isBid)
    {
        if (quote is null)
        {
            return [];
        }

        var levels = isBid ? quote.Bids : quote.Asks;
        if (levels is { Count: > 0 })
        {
            var count = Math.Min(levels.Count, MaxOrderBookDepthLevels);
            var list = new List<ScannerOrderBookLevelDto>(count);
            for (var i = 0; i < count; i++)
            {
                list.Add(new ScannerOrderBookLevelDto(levels[i].Price.Value, levels[i].Size.Value));
            }

            return list;
        }

        var topSize = isBid ? quote.BidSize.Value : quote.AskSize.Value;
        if (topSize <= 0m)
        {
            return [];
        }

        var topPrice = isBid ? quote.BidPrice.Value : quote.AskPrice.Value;
        return [new ScannerOrderBookLevelDto(topPrice, topSize)];
    }

    private static ScannerOrderSnapshotDto ToOrderSnapshot(Order order) => new()
    {
        ClientOrderId = order.ClientOrderId.Value,
        OrderId = order.OrderId.Value,
        Symbol = order.InstrumentId.Value,
        Side = order.Side.ToString(),
        LimitPrice = order.LimitPrice?.Value,
        Quantity = order.OriginalQuantity.Value,
        FilledQuantity = order.FilledQuantity.Value,
        TimeInForce = order.TimeInForce.ToString(),
        Status = order.Status.ToString(),
        IsSpreadOrder = order.IsSpreadOrder,
        SecondLegSymbol = order.SecondLeg?.InstrumentId.Value,
        SecondLegSide = order.SecondLeg?.Side.ToString(),
        Reason = order.RejectReason,
        UpdatedAtMs = ToUnixMs(order.UpdatedTimestamp),
    };

    private sealed class RunnerStrategyContext : IScannerStrategyContext
    {
        private readonly ScannerStrategyRunner _owner;

        public RunnerStrategyContext(ScannerStrategyRunner owner) => _owner = owner;

        public IReadOnlyList<InstrumentId> Universe
        {
            get
            {
                lock (_owner._gate)
                {
                    return _owner._universe.ToList();
                }
            }
        }

        public IClock Clock => _owner._clock;

        public QuoteTick? GetLatestQuote(InstrumentId symbol)
        {
            lock (_owner._gate)
            {
                return _owner._symbols.TryGetValue(symbol, out var state) ? state.LatestQuote : null;
            }
        }

        public TradeTick? GetLatestTrade(InstrumentId symbol)
        {
            lock (_owner._gate)
            {
                return _owner._symbols.TryGetValue(symbol, out var state) ? state.LatestTrade : null;
            }
        }

        public ScannerSymbolPosition GetPosition(InstrumentId symbol)
        {
            lock (_owner._gate)
            {
                return _owner.GetPositionLocked(symbol);
            }
        }

        public IReadOnlyList<Order> GetWorkingOrders(InstrumentId symbol)
        {
            lock (_owner._gate)
            {
                return _owner.GetWorkingOrdersLocked(symbol);
            }
        }

        public string SubmitSpreadLimitOrder(
            InstrumentId spreadId,
            OrderSide side,
            decimal price,
            int quantity,
            TimeInForce tif = TimeInForce.ImmediateOrCancel,
            string? tag = null)
        {
            lock (_owner._gate)
            {
                return _owner.SubmitOrderFromStrategyLocked(spreadId, side, price, quantity, tif, isSpread: true, tag);
            }
        }

        public string SubmitSingleLimitOrder(
            InstrumentId symbol,
            OrderSide side,
            decimal price,
            int quantity,
            TimeInForce tif = TimeInForce.Day,
            string? tag = null)
        {
            lock (_owner._gate)
            {
                return _owner.SubmitOrderFromStrategyLocked(symbol, side, price, quantity, tif, isSpread: false, tag);
            }
        }

        public void CancelOrder(string clientOrderId)
        {
            lock (_owner._gate)
            {
                _owner.CancelOrderFromStrategyLocked(clientOrderId);
            }
        }

        public void SetRowState(
            InstrumentId symbol,
            ScannerSignalState state,
            string? reason,
            IReadOnlyDictionary<string, string>? customColumns = null)
        {
            lock (_owner._gate)
            {
                var nowMs = _owner.NowMs();
                var symState = _owner.GetOrCreateSymbolStateLocked(symbol, nowMs);
                symState.SignalState = state;
                symState.SignalReason = reason ?? string.Empty;
                symState.UpdatedAtMs = nowMs;
                if (customColumns is not null)
                {
                    symState.CustomColumns.Clear();
                    foreach (var (key, value) in customColumns)
                    {
                        symState.CustomColumns[key] = value;
                    }
                }

                if (!string.IsNullOrWhiteSpace(reason))
                {
                    symState.Events.Add(new ScannerLogEntryDto(nowMs, StrategyLogLevel.Information.ToString(), symbol.Value, $"{state}: {reason}"));
                }

                _owner._dirtySymbols.Add(symbol);
            }
        }

        public void Log(StrategyLogLevel level, string message)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            lock (_owner._gate)
            {
                _owner.AppendRunnerLogLocked(level, null, message);
            }
        }
    }

    private sealed class SymbolRuntimeState
    {
        public SymbolRuntimeState(InstrumentId symbol, string? nearLeg, string? farLeg, long nowMs)
        {
            Symbol = symbol;
            NearLeg = nearLeg;
            FarLeg = farLeg;
            UpdatedAtMs = nowMs;
        }

        public InstrumentId Symbol { get; }

        public string? NearLeg { get; }

        public string? FarLeg { get; }

        public QuoteTick? LatestQuote { get; set; }

        public TradeTick? LatestTrade { get; set; }

        public ScannerSignalState SignalState { get; set; } = ScannerSignalState.Idle;

        public string SignalReason { get; set; } = string.Empty;

        public Dictionary<string, string> CustomColumns { get; } = new(StringComparer.Ordinal);

        public RingBuffer<ScannerFillSnapshotDto> RecentFills { get; } = new(MaxSymbolEventHistory);

        public RingBuffer<ScannerLogEntryDto> Events { get; } = new(MaxSymbolEventHistory);

        public long UpdatedAtMs { get; set; }
    }

    private sealed class LivePositionState
    {
        public int NetQuantity { get; set; }

        public decimal AvgEntryPrice { get; set; }

        public decimal RealizedPnL { get; set; }

        public decimal UnrealizedPnL { get; set; }
    }

    private sealed class RingBuffer<T>
    {
        private readonly T[] _buffer;
        private int _head;
        private int _count;

        public RingBuffer(int capacity) => _buffer = new T[capacity];

        public void Add(T item)
        {
            _buffer[_head] = item;
            _head = (_head + 1) % _buffer.Length;
            if (_count < _buffer.Length)
            {
                _count++;
            }
        }

        public void Clear()
        {
            Array.Clear(_buffer, 0, _buffer.Length);
            _head = 0;
            _count = 0;
        }

        public T[] Drain()
        {
            var items = ToArray();
            Clear();
            return items;
        }

        public T[] ToArray()
        {
            if (_count == 0)
            {
                return [];
            }

            var result = new T[_count];
            var start = _count < _buffer.Length ? 0 : _head;
            for (var i = 0; i < _count; i++)
            {
                result[i] = _buffer[(start + i) % _buffer.Length];
            }

            return result;
        }
    }

    private sealed class SystemUtcClock : IClock
    {
        public static SystemUtcClock Instance { get; } = new();

        public long UtcNowNs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;

        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

        public Guid Schedule(long timestampNs, Action callback) => Guid.NewGuid();

        public bool Cancel(Guid timerId) => false;
    }
}
