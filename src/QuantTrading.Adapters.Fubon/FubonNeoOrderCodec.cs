namespace QuantTrading.Adapters.Fubon;

using System.Globalization;
using FubonNeo.Sdk;
using QuantTrading.Abstractions;
using QuantTrading.Execution;
using QuantTrading.TradingCalendar;
using DomainOrder = QuantTrading.Domain.Order;
using QuantTrading.Domain;

public static class FubonNeoOrderCodec
{
    public const string CalendarSpreadApprovalRequiredMessage =
        "Live calendar spread orders require ADR-009 / REQ-014 approval (EnableLiveCalendarSpreadOrders=true).";

    public static FutOptOrder ToFutOptOrder(
        DomainOrder order,
        FutOptFunctions futOpt,
        IInstrumentSpecificationSource? specifications,
        Func<DateTime> taipeiClock,
        bool allowCalendarSpreadOrders = false)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(futOpt);
        ArgumentNullException.ThrowIfNull(taipeiClock);

        string brokerSymbol;
        BsAction? buySell2 = null;
        string? symbol2 = null;
        InstrumentId sessionInstrumentId;

        if (order.IsSpreadOrder)
        {
            if (!allowCalendarSpreadOrders)
            {
                throw new InvalidOperationException(CalendarSpreadApprovalRequiredMessage);
            }

            if (order.TimeInForce is not (QuantTrading.Domain.TimeInForce.Day or QuantTrading.Domain.TimeInForce.ImmediateOrCancel))
            {
                throw new InvalidOperationException(
                    "Calendar spread orders only support Day (ROD) or ImmediateOrCancel (IOC) time in force.");
            }

            var secondLeg = order.SecondLeg!;
            if (order.Side is OrderSide.Unknown
                || secondLeg.Side is OrderSide.Unknown
                || secondLeg.Side == order.Side)
            {
                throw new InvalidOperationException(
                    "Calendar spread orders require explicit opposing leg sides (Buy/Sell).");
            }

            if (!CalendarSpreadSymbol.TryValidateLegOrder(
                    order.InstrumentId,
                    secondLeg.InstrumentId,
                    out var spread,
                    out var legError))
            {
                throw new InvalidOperationException(legError);
            }

            brokerSymbol = ResolveSpreadLegBrokerSymbol(
                spread!.NearLeg,
                spread.ProductRoot,
                spread.NearExpiryYyyyMm,
                futOpt,
                specifications);
            symbol2 = ResolveSpreadLegBrokerSymbol(
                spread.FarLeg,
                spread.ProductRoot,
                spread.FarExpiryYyyyMm,
                futOpt,
                specifications);
            buySell2 = secondLeg.Side == OrderSide.Buy ? BsAction.Buy : BsAction.Sell;
            sessionInstrumentId = ResolveSpreadSessionInstrument(spread, specifications);
        }
        else
        {
            var (product, expiry) = FubonNeoInstrumentCodec.SplitOutright(order.InstrumentId);
            var orderSymbol = specifications is not null
                ? FubonInstrumentSymbols.ResolveOrderSymbol(specifications, order.InstrumentId)
                : null;
            if (specifications is not null && string.IsNullOrWhiteSpace(orderSymbol))
            {
                throw new InvalidOperationException(
                    $"Cannot submit order for '{order.InstrumentId.Value}': brokerSymbols.order is not configured.");
            }

            brokerSymbol = orderSymbol ?? futOpt.ConvertSymbol(product, expiry, null, null);
            sessionInstrumentId = order.InstrumentId;
        }

        var sessionOverride = FubonNeoFutOptSessionResolver.ParseOverride(order.Tags);
        var session = FubonNeoFutOptSessionResolver.Resolve(
            sessionInstrumentId,
            taipeiClock(),
            specifications,
            sessionOverride);
        if (!session.Accepted)
        {
            throw new InvalidOperationException(session.RejectionMessage ?? "Order is outside acceptance hours.");
        }

        var futOptOrderType = ResolveFutOptOrderType(order.Tags);
        if (futOptOrderType == FutOptOrderType.FdayTrade
            && session.MarketType is FutOptMarketType.FutureNight or FutOptMarketType.OptionNight)
        {
            throw new InvalidOperationException("當沖委託不支援夜盤。");
        }

        var priceType = ResolveFutOptPriceType(order);
        if (priceType == FutOptPriceType.RangeMarket
            && order.TimeInForce == QuantTrading.Domain.TimeInForce.Day)
        {
            throw new InvalidOperationException("範圍市價委託不可使用 ROD，請選 IOC 或 FOK。");
        }

        if (order.OrderType == QuantTrading.Domain.OrderType.Limit && order.LimitPrice is null)
        {
            throw new InvalidOperationException("Limit order is missing LimitPrice.");
        }

        var priceString = order.OrderType == QuantTrading.Domain.OrderType.Limit
            ? order.LimitPrice!.Value.Value.ToString(CultureInfo.InvariantCulture)
            : null;

        var tif = order.TimeInForce switch
        {
            QuantTrading.Domain.TimeInForce.Day => FubonNeo.Sdk.TimeInForce.Rod,
            QuantTrading.Domain.TimeInForce.ImmediateOrCancel => FubonNeo.Sdk.TimeInForce.Ioc,
            QuantTrading.Domain.TimeInForce.FillOrKill => FubonNeo.Sdk.TimeInForce.Fok,
            _ => throw new NotSupportedException($"Time in force {order.TimeInForce} is not supported."),
        };

        return new FutOptOrder(
            order.Side == OrderSide.Buy ? BsAction.Buy : BsAction.Sell,
            brokerSymbol,
            buySell2,
            symbol2,
            priceString,
            (long)order.LeavesQuantity.Value,
            session.MarketType,
            priceType,
            tif,
            futOptOrderType,
            order.ClientOrderId.Value);
    }

    private static string ResolveSpreadLegBrokerSymbol(
        InstrumentId legId,
        string productRoot,
        string expiryYyyyMm,
        FutOptFunctions futOpt,
        IInstrumentSpecificationSource? specifications)
    {
        if (specifications is null)
        {
            return futOpt.ConvertSymbol(productRoot, expiryYyyyMm, null, null);
        }

        var orderSymbol = FubonInstrumentSymbols.ResolveOrderSymbol(specifications, legId);
        if (string.IsNullOrWhiteSpace(orderSymbol)
            && specifications is TaifexInstrumentSpecificationSource taifex
            && taifex.TryResolveCanonicalProductFromBrokerPrefix(productRoot) is { } canonicalProduct)
        {
            orderSymbol = FubonInstrumentSymbols.ResolveOrderSymbol(
                specifications,
                new InstrumentId($"{canonicalProduct}-{expiryYyyyMm}"));
        }

        if (string.IsNullOrWhiteSpace(orderSymbol))
        {
            throw new InvalidOperationException(
                $"Cannot submit order for '{legId.Value}': brokerSymbols.order is not configured.");
        }

        var trimmed = orderSymbol.Trim();
        return IsContractSymbolForExpiry(trimmed, expiryYyyyMm)
            ? trimmed
            : TaifexBrokerContractCodec.FormatMarketDataSymbol(trimmed, expiryYyyyMm);
    }

    private static bool IsContractSymbolForExpiry(string symbol, string expiryYyyyMm)
    {
        if (symbol.Length > 6 && symbol.EndsWith(expiryYyyyMm, StringComparison.Ordinal))
        {
            return true;
        }

        if (symbol.Length >= 5
            && expiryYyyyMm.Length == 6
            && int.TryParse(expiryYyyyMm.AsSpan(4, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var month)
            && month is >= 1 and <= 12)
        {
            var expectedMonthLetter = (char)('A' + month - 1);
            var expectedYearDigit = expiryYyyyMm[3];
            return char.ToUpperInvariant(symbol[^2]) == expectedMonthLetter
                && symbol[^1] == expectedYearDigit;
        }

        return false;
    }

    private static InstrumentId ResolveSpreadSessionInstrument(
        CalendarSpreadSymbol spread,
        IInstrumentSpecificationSource? specifications)
    {
        if (specifications is TaifexInstrumentSpecificationSource taifex
            && taifex.TryResolveCanonicalProductFromBrokerPrefix(spread.ProductRoot) is { } canonical)
        {
            return new InstrumentId($"{canonical}-{spread.NearExpiryYyyyMm}");
        }

        return spread.NearLeg;
    }

    private static FutOptPriceType ResolveFutOptPriceType(DomainOrder order)
    {
        if (order.Tags is not null
            && order.Tags.TryGetValue(FubonOrderTags.PriceType, out var tag)
            && string.Equals(tag, "RangeMarket", StringComparison.OrdinalIgnoreCase))
        {
            return FutOptPriceType.RangeMarket;
        }

        return order.OrderType switch
        {
            QuantTrading.Domain.OrderType.Limit => FutOptPriceType.Limit,
            QuantTrading.Domain.OrderType.Market => FutOptPriceType.Market,
            _ => throw new NotSupportedException($"Order type {order.OrderType} is not supported."),
        };
    }

    private static FutOptOrderType ResolveFutOptOrderType(IReadOnlyDictionary<string, string>? tags)
    {
        if (tags is null || !tags.TryGetValue(FubonOrderTags.FutOptOrderType, out var raw))
        {
            return FutOptOrderType.Auto;
        }

        return raw.Trim().ToUpperInvariant() switch
        {
            "NEW" or "新倉" => FutOptOrderType.New,
            "CLOSE" or "平倉" => FutOptOrderType.Close,
            "FDAYTRADE" or "當沖" => FutOptOrderType.FdayTrade,
            _ => FutOptOrderType.Auto,
        };
    }
}