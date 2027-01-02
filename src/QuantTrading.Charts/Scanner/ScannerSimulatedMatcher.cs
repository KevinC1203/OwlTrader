namespace QuantTrading.Charts.Scanner;

using System.Globalization;
using QuantTrading.Domain;
using QuantTrading.Strategy;

/// <summary>
/// Live-quote local simulated matcher for single-leg and native calendar-spread orders (REQ-014 AC05, ADR-003).
/// All price, average entry, fee, and PnL calculations strictly use <see cref="decimal"/>.
/// </summary>
public sealed class ScannerSimulatedMatcher
{
    private const string EventSource = "scanner-sim-matcher";
    private const string DefaultCurrency = "TWD";

    private readonly object _gate = new();
    private readonly decimal _defaultPointValueTwd;
    private readonly decimal _defaultFeePerLotTwd;
    private readonly Func<InstrumentId, decimal>? _pointValueResolver;
    private readonly Func<InstrumentId, decimal>? _feePerLotResolver;

    private readonly Dictionary<InstrumentId, QuoteTick> _latestQuotes = new();
    private readonly Dictionary<string, Order> _workingOrders = new(StringComparer.Ordinal);
    private readonly List<string> _workingOrderSequence = [];
    private readonly HashSet<string> _seenClientOrderIds = new(StringComparer.Ordinal);
    private readonly Dictionary<InstrumentId, MutablePosition> _positions = new();

    private long _orderSeq;
    private long _fillSeq;
    private long _eventSeq;

    public ScannerSimulatedMatcher(
        decimal pointValueTwd = 200m,
        decimal feePerLotTwd = 50m,
        Func<InstrumentId, decimal>? pointValueResolver = null,
        Func<InstrumentId, decimal>? feePerLotResolver = null)
    {
        if (pointValueTwd <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(pointValueTwd), "Point value must be positive.");
        }

        if (feePerLotTwd < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(feePerLotTwd), "Fee per lot cannot be negative.");
        }

        _defaultPointValueTwd = pointValueTwd;
        _defaultFeePerLotTwd = feePerLotTwd;
        _pointValueResolver = pointValueResolver;
        _feePerLotResolver = feePerLotResolver;
    }

    public OrderEvent SubmitOrder(OrderRequest request, UtcNanoseconds now)
    {
        ArgumentNullException.ThrowIfNull(request);

        lock (_gate)
        {
            var orderId = new OrderId(string.Create(CultureInfo.InvariantCulture, $"SIM-{++_orderSeq}"));
            var validationError = ValidateRequest(request);
            if (validationError is not null)
            {
                var rejected = CreateOrder(
                    orderId,
                    request,
                    now,
                    OrderStatus.Rejected,
                    filledQty: 0m,
                    leavesQty: 0m,
                    closedQty: request.Quantity.Value,
                    rejectReason: validationError);
                return CreateEvent(OrderEventKind.Rejected, rejected, now, fill: null, reason: validationError);
            }

            if (!_seenClientOrderIds.Add(request.ClientOrderId.Value))
            {
                const string dupReason = "Duplicate ClientOrderId.";
                var rejected = CreateOrder(
                    orderId,
                    request,
                    now,
                    OrderStatus.Rejected,
                    filledQty: 0m,
                    leavesQty: 0m,
                    closedQty: request.Quantity.Value,
                    rejectReason: dupReason);
                return CreateEvent(OrderEventKind.Rejected, rejected, now, fill: null, reason: dupReason);
            }

            if (_latestQuotes.TryGetValue(request.InstrumentId, out var quote)
                && TryMatchAgainstQuote(request.Side, request.OrderType, request.LimitPrice, quote, out var fillPrice))
            {
                var filledOrder = CreateOrder(
                    orderId,
                    request,
                    now,
                    OrderStatus.Filled,
                    filledQty: request.Quantity.Value,
                    leavesQty: 0m,
                    closedQty: 0m,
                    rejectReason: null);
                var fill = ApplyFillAndCreateRecord(filledOrder, fillPrice, now, quote);
                return CreateEvent(OrderEventKind.Filled, filledOrder, now, fill, reason: null);
            }

            if (request.TimeInForce is TimeInForce.ImmediateOrCancel or TimeInForce.FillOrKill
                || request.OrderType == OrderType.Market)
            {
                var cancelReason = request.OrderType == OrderType.Market
                    ? "No opposing quote available for market order."
                    : "IOC order did not match immediately.";
                var canceled = CreateOrder(
                    orderId,
                    request,
                    now,
                    OrderStatus.Canceled,
                    filledQty: 0m,
                    leavesQty: 0m,
                    closedQty: request.Quantity.Value,
                    rejectReason: cancelReason);
                return CreateEvent(OrderEventKind.Canceled, canceled, now, fill: null, reason: cancelReason);
            }

            var accepted = CreateOrder(
                orderId,
                request,
                now,
                OrderStatus.Accepted,
                filledQty: 0m,
                leavesQty: request.Quantity.Value,
                closedQty: 0m,
                rejectReason: null);
            _workingOrders[accepted.ClientOrderId.Value] = accepted;
            _workingOrderSequence.Add(accepted.ClientOrderId.Value);
            return CreateEvent(OrderEventKind.Accepted, accepted, now, fill: null, reason: null);
        }
    }

    public IReadOnlyList<OrderEvent> OnQuote(QuoteTick quote)
    {
        ArgumentNullException.ThrowIfNull(quote);

        lock (_gate)
        {
            _latestQuotes[quote.InstrumentId] = quote;
            List<OrderEvent>? events = null;

            for (var i = 0; i < _workingOrderSequence.Count; i++)
            {
                var clientOrderId = _workingOrderSequence[i];
                if (!_workingOrders.TryGetValue(clientOrderId, out var working)
                    || working.InstrumentId != quote.InstrumentId)
                {
                    continue;
                }

                if (!TryMatchAgainstQuote(working.Side, working.OrderType, working.LimitPrice, quote, out var fillPrice))
                {
                    continue;
                }

                _workingOrders.Remove(clientOrderId);
                _workingOrderSequence.RemoveAt(i);
                i--;

                var filledOrder = working with
                {
                    FilledQuantity = working.OriginalQuantity,
                    LeavesQuantity = Quantity.Zero,
                    ClosedQuantity = Quantity.Zero,
                    Status = OrderStatus.Filled,
                    UpdatedTimestamp = quote.ReceiveTimestamp,
                };
                OrderQuantityInvariant.Validate(filledOrder);

                var fill = ApplyFillAndCreateRecord(filledOrder, fillPrice, quote.ReceiveTimestamp, quote);
                events ??= [];
                events.Add(CreateEvent(OrderEventKind.Filled, filledOrder, quote.ReceiveTimestamp, fill, reason: null));
            }

            if (_positions.TryGetValue(quote.InstrumentId, out var pos))
            {
                UpdateUnrealizedPnL(quote.InstrumentId, pos, quote);
            }

            return events is null ? [] : events;
        }
    }

    public OrderEvent? CancelOrder(string clientOrderId, UtcNanoseconds now)
    {
        if (string.IsNullOrWhiteSpace(clientOrderId))
        {
            return null;
        }

        lock (_gate)
        {
            var key = clientOrderId.Trim();
            if (!_workingOrders.Remove(key, out var working))
            {
                return null;
            }

            _workingOrderSequence.Remove(key);
            var canceled = working with
            {
                LeavesQuantity = Quantity.Zero,
                ClosedQuantity = new Quantity(working.OriginalQuantity.Value - working.FilledQuantity.Value),
                Status = OrderStatus.Canceled,
                UpdatedTimestamp = now,
            };
            OrderQuantityInvariant.Validate(canceled);
            return CreateEvent(OrderEventKind.Canceled, canceled, now, fill: null, reason: "Canceled by request.");
        }
    }

    public IReadOnlyList<OrderEvent> CancelAll(UtcNanoseconds now)
    {
        lock (_gate)
        {
            if (_workingOrderSequence.Count == 0)
            {
                return [];
            }

            var results = new List<OrderEvent>(_workingOrderSequence.Count);
            foreach (var key in _workingOrderSequence)
            {
                if (!_workingOrders.Remove(key, out var working))
                {
                    continue;
                }

                var canceled = working with
                {
                    LeavesQuantity = Quantity.Zero,
                    ClosedQuantity = new Quantity(working.OriginalQuantity.Value - working.FilledQuantity.Value),
                    Status = OrderStatus.Canceled,
                    UpdatedTimestamp = now,
                };
                OrderQuantityInvariant.Validate(canceled);
                results.Add(CreateEvent(OrderEventKind.Canceled, canceled, now, fill: null, reason: "Canceled by CancelAll."));
            }

            _workingOrderSequence.Clear();
            return results;
        }
    }

    /// <summary>
    /// Closes all non-zero simulated positions at opposing top-of-book, fallback price, or average entry price.
    /// </summary>
    public IReadOnlyList<OrderEvent> FlattenPositions(
        UtcNanoseconds now,
        StrategyId strategyId,
        AccountId? accountId = null,
        Func<InstrumentId, decimal?>? fallbackPriceResolver = null)
    {
        lock (_gate)
        {
            List<OrderEvent>? events = null;
            foreach (var (symbol, pos) in _positions)
            {
                if (pos.NetQuantity == 0)
                {
                    continue;
                }

                var side = pos.NetQuantity > 0 ? OrderSide.Sell : OrderSide.Buy;
                var qty = Math.Abs(pos.NetQuantity);
                var fillPrice = ResolveFlattenPrice(symbol, side, pos.AvgEntryPrice, fallbackPriceResolver);
                OrderSpreadLeg? secondLeg = null;
                if (CalendarSpreadSymbol.TryParse(symbol, out var spread, out _))
                {
                    secondLeg = new OrderSpreadLeg(
                        spread!.FarLeg,
                        side == OrderSide.Buy ? OrderSide.Sell : OrderSide.Buy);
                }

                var clientOrderId = CompactClientOrderIdGenerator.Next('F');
                _seenClientOrderIds.Add(clientOrderId.Value);
                var orderId = new OrderId(string.Create(CultureInfo.InvariantCulture, $"SIM-FLAT-{++_orderSeq}"));
                var order = new Order
                {
                    OrderId = orderId,
                    ClientOrderId = clientOrderId,
                    InstrumentId = symbol,
                    Side = side,
                    OrderType = OrderType.Limit,
                    OriginalQuantity = new Quantity(qty),
                    FilledQuantity = new Quantity(qty),
                    LeavesQuantity = Quantity.Zero,
                    ClosedQuantity = Quantity.Zero,
                    LimitPrice = new Price(fillPrice),
                    TimeInForce = TimeInForce.ImmediateOrCancel,
                    Status = OrderStatus.Filled,
                    StrategyId = strategyId,
                    AccountId = accountId,
                    CreatedTimestamp = now,
                    UpdatedTimestamp = now,
                    SecondLeg = secondLeg,
                    Tags = new Dictionary<string, string>(StringComparer.Ordinal) { ["tag"] = "flatten" },
                };
                OrderQuantityInvariant.Validate(order);

                _latestQuotes.TryGetValue(symbol, out var latestQuote);
                var fill = ApplyFillAndCreateRecord(order, fillPrice, now, latestQuote);
                events ??= [];
                events.Add(CreateEvent(OrderEventKind.Filled, order, now, fill, reason: "flatten"));
            }

            return events is null ? [] : events;
        }
    }

    public ScannerSymbolPosition GetPosition(InstrumentId symbol)
    {
        lock (_gate)
        {
            return _positions.TryGetValue(symbol, out var pos)
                ? new ScannerSymbolPosition(pos.NetQuantity, pos.AvgEntryPrice, pos.RealizedPnL, pos.UnrealizedPnL)
                : ScannerSymbolPosition.Flat;
        }
    }

    public IReadOnlyDictionary<InstrumentId, ScannerSymbolPosition> GetAllPositions()
    {
        lock (_gate)
        {
            var result = new Dictionary<InstrumentId, ScannerSymbolPosition>(_positions.Count);
            foreach (var (symbol, pos) in _positions)
            {
                result[symbol] = new ScannerSymbolPosition(
                    pos.NetQuantity,
                    pos.AvgEntryPrice,
                    pos.RealizedPnL,
                    pos.UnrealizedPnL);
            }

            return result;
        }
    }

    public IReadOnlyList<Order> GetWorkingOrders(InstrumentId symbol)
    {
        lock (_gate)
        {
            List<Order>? matches = null;
            foreach (var key in _workingOrderSequence)
            {
                if (_workingOrders.TryGetValue(key, out var order) && order.InstrumentId == symbol)
                {
                    matches ??= [];
                    matches.Add(order);
                }
            }

            return matches is null ? [] : matches;
        }
    }

    public IReadOnlyList<Order> GetAllWorkingOrders()
    {
        lock (_gate)
        {
            if (_workingOrderSequence.Count == 0)
            {
                return [];
            }

            var list = new List<Order>(_workingOrderSequence.Count);
            foreach (var key in _workingOrderSequence)
            {
                if (_workingOrders.TryGetValue(key, out var order))
                {
                    list.Add(order);
                }
            }

            return list;
        }
    }

    internal static void ApplyDecimalFill(
        ref int netQuantity,
        ref decimal avgEntryPrice,
        ref decimal realizedPnL,
        OrderSide side,
        int fillQuantity,
        decimal fillPrice,
        decimal pointValueTwd,
        decimal commissionTwd)
    {
        var signedQty = side == OrderSide.Buy ? fillQuantity : -fillQuantity;
        var prevQty = netQuantity;

        if (prevQty == 0)
        {
            netQuantity = signedQty;
            avgEntryPrice = fillPrice;
        }
        else if ((prevQty > 0 && signedQty > 0) || (prevQty < 0 && signedQty < 0))
        {
            var absPrev = Math.Abs(prevQty);
            var absFill = Math.Abs(signedQty);
            avgEntryPrice = ((avgEntryPrice * absPrev) + (fillPrice * absFill)) / (absPrev + absFill);
            netQuantity = prevQty + signedQty;
        }
        else
        {
            var absPrev = Math.Abs(prevQty);
            var absFill = Math.Abs(signedQty);
            var closedQty = Math.Min(absPrev, absFill);
            var priceDiff = prevQty > 0
                ? fillPrice - avgEntryPrice
                : avgEntryPrice - fillPrice;
            realizedPnL += priceDiff * closedQty * pointValueTwd;

            var remaining = prevQty + signedQty;
            netQuantity = remaining;
            if (remaining == 0)
            {
                avgEntryPrice = 0m;
            }
            else if (Math.Sign(remaining) != Math.Sign(prevQty))
            {
                avgEntryPrice = fillPrice;
            }
        }

        realizedPnL -= commissionTwd;
    }

    internal static bool TryComputeDecimalUnrealizedPnL(
        int netQuantity,
        decimal avgEntryPrice,
        decimal pointValueTwd,
        QuoteTick? quote,
        out decimal unrealizedPnL)
    {
        if (netQuantity == 0)
        {
            unrealizedPnL = 0m;
            return true;
        }

        if (quote is null || (quote.BidSize.Value <= 0m && quote.AskSize.Value <= 0m))
        {
            unrealizedPnL = 0m;
            return false;
        }

        if (netQuantity > 0)
        {
            var mark = quote.BidSize.Value > 0m ? quote.BidPrice.Value : quote.AskPrice.Value;
            unrealizedPnL = (mark - avgEntryPrice) * netQuantity * pointValueTwd;
            return true;
        }

        var shortMark = quote.AskSize.Value > 0m ? quote.AskPrice.Value : quote.BidPrice.Value;
        unrealizedPnL = (avgEntryPrice - shortMark) * Math.Abs(netQuantity) * pointValueTwd;
        return true;
    }

    private static string? ValidateRequest(OrderRequest request)
    {
        try
        {
            OrderRequestValidation.ValidateShape(request);
        }
        catch (ArgumentException ex)
        {
            return ex.Message;
        }

        if (decimal.Truncate(request.Quantity.Value) != request.Quantity.Value)
        {
            return "Simulated futures/spread order quantity must be a whole integer lot count.";
        }

        if (request.IsSpreadOrder)
        {
            if (request.TimeInForce is not (TimeInForce.Day or TimeInForce.ImmediateOrCancel))
            {
                return "Calendar spread orders only support Day (ROD) or ImmediateOrCancel (IOC) time in force.";
            }

            if (!CalendarSpreadSymbol.TryValidateLegOrder(
                    request.InstrumentId,
                    request.SecondLeg!.InstrumentId,
                    out _,
                    out var legError))
            {
                return legError;
            }
        }

        return null;
    }

    private static bool TryMatchAgainstQuote(
        OrderSide side,
        OrderType orderType,
        Price? limitPrice,
        QuoteTick quote,
        out decimal fillPrice)
    {
        if (side == OrderSide.Buy)
        {
            if (quote.AskSize.Value > 0m
                && (orderType == OrderType.Market || (limitPrice is { } lp && quote.AskPrice.Value <= lp.Value)))
            {
                fillPrice = quote.AskPrice.Value;
                return true;
            }
        }
        else if (side == OrderSide.Sell)
        {
            if (quote.BidSize.Value > 0m
                && (orderType == OrderType.Market || (limitPrice is { } lp && quote.BidPrice.Value >= lp.Value)))
            {
                fillPrice = quote.BidPrice.Value;
                return true;
            }
        }

        fillPrice = 0m;
        return false;
    }

    private decimal ResolveFlattenPrice(
        InstrumentId symbol,
        OrderSide closingSide,
        decimal avgEntryPrice,
        Func<InstrumentId, decimal?>? fallbackPriceResolver)
    {
        if (_latestQuotes.TryGetValue(symbol, out var quote))
        {
            if (closingSide == OrderSide.Sell && quote.BidSize.Value > 0m)
            {
                return quote.BidPrice.Value;
            }

            if (closingSide == OrderSide.Buy && quote.AskSize.Value > 0m)
            {
                return quote.AskPrice.Value;
            }
        }

        var fallback = fallbackPriceResolver?.Invoke(symbol);
        return fallback ?? avgEntryPrice;
    }

    private Fill ApplyFillAndCreateRecord(
        Order filledOrder,
        decimal fillPrice,
        UtcNanoseconds now,
        QuoteTick? quote)
    {
        var qtyInt = (int)filledOrder.FilledQuantity.Value;
        var pointValue = ResolvePointValue(filledOrder.InstrumentId);
        var commission = qtyInt * ResolveFeePerLot(filledOrder.InstrumentId);

        if (!_positions.TryGetValue(filledOrder.InstrumentId, out var pos))
        {
            pos = new MutablePosition();
            _positions[filledOrder.InstrumentId] = pos;
        }

        var netQty = pos.NetQuantity;
        var avgEntry = pos.AvgEntryPrice;
        var realized = pos.RealizedPnL;
        ApplyDecimalFill(
            ref netQty,
            ref avgEntry,
            ref realized,
            filledOrder.Side,
            qtyInt,
            fillPrice,
            pointValue,
            commission);
        pos.NetQuantity = netQty;
        pos.AvgEntryPrice = avgEntry;
        pos.RealizedPnL = realized;
        UpdateUnrealizedPnL(filledOrder.InstrumentId, pos, quote);

        return new Fill
        {
            FillId = new FillId(string.Create(CultureInfo.InvariantCulture, $"SIM-FILL-{++_fillSeq}")),
            OrderId = filledOrder.OrderId,
            InstrumentId = filledOrder.InstrumentId,
            Price = new Price(fillPrice),
            Quantity = filledOrder.FilledQuantity,
            Side = filledOrder.Side,
            Commission = new Money(commission),
            Currency = DefaultCurrency,
            EventTimestamp = now,
            ReceiveTimestamp = now,
        };
    }

    private void UpdateUnrealizedPnL(InstrumentId symbol, MutablePosition pos, QuoteTick? quote)
    {
        if (TryComputeDecimalUnrealizedPnL(
                pos.NetQuantity,
                pos.AvgEntryPrice,
                ResolvePointValue(symbol),
                quote,
                out var unrealized))
        {
            pos.UnrealizedPnL = unrealized;
        }
    }

    private decimal ResolvePointValue(InstrumentId symbol)
    {
        var resolved = _pointValueResolver?.Invoke(symbol) ?? _defaultPointValueTwd;
        return resolved > 0m ? resolved : _defaultPointValueTwd;
    }

    private decimal ResolveFeePerLot(InstrumentId symbol)
    {
        var resolved = _feePerLotResolver?.Invoke(symbol) ?? _defaultFeePerLotTwd;
        return resolved >= 0m ? resolved : _defaultFeePerLotTwd;
    }

    private static Order CreateOrder(
        OrderId orderId,
        OrderRequest request,
        UtcNanoseconds now,
        OrderStatus status,
        decimal filledQty,
        decimal leavesQty,
        decimal closedQty,
        string? rejectReason)
    {
        var order = new Order
        {
            OrderId = orderId,
            ClientOrderId = request.ClientOrderId,
            InstrumentId = request.InstrumentId,
            Side = request.Side,
            OrderType = request.OrderType,
            OriginalQuantity = request.Quantity,
            FilledQuantity = new Quantity(filledQty),
            LeavesQuantity = new Quantity(leavesQty),
            ClosedQuantity = new Quantity(closedQty),
            LimitPrice = request.LimitPrice,
            TimeInForce = request.TimeInForce,
            Status = status,
            StrategyId = request.StrategyId,
            AccountId = request.AccountId,
            CreatedTimestamp = now,
            UpdatedTimestamp = now,
            RejectReason = rejectReason,
            SecondLeg = request.SecondLeg,
            Tags = request.Tags,
        };
        OrderQuantityInvariant.Validate(order);
        return order;
    }

    private OrderEvent CreateEvent(
        OrderEventKind kind,
        Order order,
        UtcNanoseconds now,
        Fill? fill,
        string? reason)
    {
        return new OrderEvent
        {
            Envelope = new EventEnvelope
            {
                EventId = EventId.New(),
                SequenceNumber = ++_eventSeq,
                EventTimestampNs = now.Value,
                ReceiveTimestampNs = now.Value,
                Source = EventSource,
            },
            Kind = kind,
            Order = order,
            Fill = fill,
            Reason = reason,
        };
    }

    private sealed class MutablePosition
    {
        public int NetQuantity { get; set; }

        public decimal AvgEntryPrice { get; set; }

        public decimal RealizedPnL { get; set; }

        public decimal UnrealizedPnL { get; set; }
    }
}
