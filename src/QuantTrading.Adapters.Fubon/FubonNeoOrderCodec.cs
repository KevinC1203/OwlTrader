namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Abstractions;
using QuantTrading.Execution;
using DomainOrder = QuantTrading.Domain.Order;
using QuantTrading.Domain;

public static class FubonNeoOrderCodec
{
    public static FutOptOrder ToFutOptOrder(
        DomainOrder order,
        FutOptFunctions futOpt,
        IInstrumentSpecificationSource? specifications,
        Func<DateTime> taipeiClock)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(futOpt);
        ArgumentNullException.ThrowIfNull(taipeiClock);

        var (product, expiry) = FubonNeoInstrumentCodec.SplitOutright(order.InstrumentId);
        var orderSymbol = specifications is not null
            ? FubonInstrumentSymbols.ResolveOrderSymbol(specifications, order.InstrumentId)
            : null;
        if (specifications is not null && string.IsNullOrWhiteSpace(orderSymbol))
        {
            throw new InvalidOperationException(
                $"Cannot submit order for '{order.InstrumentId.Value}': brokerSymbols.order is not configured.");
        }

        var brokerSymbol = orderSymbol ?? futOpt.ConvertSymbol(product, expiry, null, null);

        var sessionOverride = FubonNeoFutOptSessionResolver.ParseOverride(order.Tags);
        var session = FubonNeoFutOptSessionResolver.Resolve(
            order.InstrumentId,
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

        var priceString = order.OrderType == QuantTrading.Domain.OrderType.Limit
            ? order.LimitPrice!.Value.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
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
            buySell2: null,
            symbol2: null,
            priceString,
            (long)order.LeavesQuantity.Value,
            session.MarketType,
            priceType,
            tif,
            futOptOrderType,
            order.ClientOrderId.Value);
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