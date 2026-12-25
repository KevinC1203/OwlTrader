namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using DomainOrder = QuantTrading.Domain.Order;
using DomainOrderType = QuantTrading.Domain.OrderType;
using DomainTimeInForce = QuantTrading.Domain.TimeInForce;
using QuantTrading.Domain;

public static class FubonNeoStockOrderCodec
{
    public static FubonNeo.Sdk.Order ToStockOrder(DomainOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var priceType = order.OrderType switch
        {
            DomainOrderType.Limit => PriceType.Limit,
            DomainOrderType.Market => PriceType.Market,
            _ => throw new NotSupportedException($"Order type {order.OrderType} is not supported."),
        };

        var priceString = order.OrderType == DomainOrderType.Limit
            ? order.LimitPrice!.Value.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : null;

        var tif = order.TimeInForce switch
        {
            DomainTimeInForce.Day => FubonNeo.Sdk.TimeInForce.Rod,
            DomainTimeInForce.ImmediateOrCancel => FubonNeo.Sdk.TimeInForce.Ioc,
            DomainTimeInForce.FillOrKill => FubonNeo.Sdk.TimeInForce.Fok,
            _ => throw new NotSupportedException($"Time in force {order.TimeInForce} is not supported."),
        };

        var lotKind = ParseLotKind(order.Tags);
        var marketType = lotKind == StockLotKind.IntradayOdd ? MarketType.IntradayOdd : MarketType.Common;
        var shares = ToBrokerShareQuantity(order, lotKind);

        return new FubonNeo.Sdk.Order(
            order.Side == OrderSide.Buy ? BsAction.Buy : BsAction.Sell,
            order.InstrumentId.Value,
            priceString,
            shares,
            marketType,
            priceType,
            tif,
            FubonNeo.Sdk.OrderType.Stock,
            order.ClientOrderId.Value);
    }

    private enum StockLotKind
    {
        Common,
        IntradayOdd,
    }

    private static StockLotKind ParseLotKind(IReadOnlyDictionary<string, string>? tags)
    {
        if (tags is not null
            && tags.TryGetValue(FubonOrderTags.StockLotKind, out var raw)
            && string.Equals(raw, "IntradayOdd", StringComparison.OrdinalIgnoreCase))
        {
            return StockLotKind.IntradayOdd;
        }

        return StockLotKind.Common;
    }

    private static long ToBrokerShareQuantity(DomainOrder order, StockLotKind lotKind)
    {
        var qty = order.LeavesQuantity.Value;
        if (lotKind == StockLotKind.IntradayOdd)
        {
            if (qty < 1 || qty > 999)
            {
                throw new InvalidOperationException("零股數量須為 1–999 股。");
            }

            return (long)qty;
        }

        var shares = qty * 1000;
        if (shares < 1000 || shares > 499_000 || shares % 1000 != 0)
        {
            throw new InvalidOperationException("整股委託須以張為單位，券商端為 1000–499000 股且為 1000 的倍數。");
        }

        return (long)shares;
    }
}