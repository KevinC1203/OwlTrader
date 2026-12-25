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
            : "0";

        var tif = order.TimeInForce switch
        {
            DomainTimeInForce.Day => FubonNeo.Sdk.TimeInForce.Rod,
            DomainTimeInForce.ImmediateOrCancel => FubonNeo.Sdk.TimeInForce.Ioc,
            DomainTimeInForce.FillOrKill => FubonNeo.Sdk.TimeInForce.Fok,
            _ => throw new NotSupportedException($"Time in force {order.TimeInForce} is not supported."),
        };

        return new FubonNeo.Sdk.Order(
            order.Side == OrderSide.Buy ? BsAction.Buy : BsAction.Sell,
            order.InstrumentId.Value,
            priceString,
            (long)order.LeavesQuantity.Value,
            MarketType.Common,
            priceType,
            tif,
            FubonNeo.Sdk.OrderType.Stock,
            order.ClientOrderId.Value);
    }
}