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
        Func<TradingSessionKind> sessionKind)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(futOpt);

        var (product, expiry) = FubonNeoInstrumentCodec.SplitOutright(order.InstrumentId);
        var orderSymbol = specifications is not null
            ? FubonInstrumentSymbols.ResolveOrderSymbol(specifications, order.InstrumentId)
            : null;
        var brokerSymbol = orderSymbol ?? futOpt.ConvertSymbol(product, expiry, null, null);

        var priceType = order.OrderType switch
        {
            QuantTrading.Domain.OrderType.Limit => FutOptPriceType.Limit,
            QuantTrading.Domain.OrderType.Market => FutOptPriceType.Market,
            _ => throw new NotSupportedException($"Order type {order.OrderType} is not supported."),
        };

        var priceString = order.OrderType == QuantTrading.Domain.OrderType.Limit
            ? order.LimitPrice!.Value.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : "0";

        var tif = order.TimeInForce switch
        {
            QuantTrading.Domain.TimeInForce.Day => FubonNeo.Sdk.TimeInForce.Rod,
            QuantTrading.Domain.TimeInForce.ImmediateOrCancel => FubonNeo.Sdk.TimeInForce.Ioc,
            QuantTrading.Domain.TimeInForce.FillOrKill => FubonNeo.Sdk.TimeInForce.Fok,
            _ => throw new NotSupportedException($"Time in force {order.TimeInForce} is not supported."),
        };

        var session = sessionKind();
        var assetClass = InstrumentAssetClassifier.Classify(order.InstrumentId);
        var marketType = assetClass == AssetClass.Option
            ? FutOptMarketType.Option
            : session == TradingSessionKind.Night
                ? FutOptMarketType.FutureNight
                : FutOptMarketType.Future;

        return new FutOptOrder(
            order.Side == OrderSide.Buy ? BsAction.Buy : BsAction.Sell,
            brokerSymbol,
            buySell2: null,
            symbol2: null,
            priceString,
            (long)order.LeavesQuantity.Value,
            marketType,
            priceType,
            tif,
            FutOptOrderType.Auto,
            order.ClientOrderId.Value);
    }
}