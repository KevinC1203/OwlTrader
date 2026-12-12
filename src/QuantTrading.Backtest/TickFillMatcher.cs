namespace QuantTrading.Backtest;

using QuantTrading.Domain;

public static class TickFillMatcher
{
    public static bool TryMatch(
        Order order,
        TradeTick trade,
        BacktestFillOptions options,
        out decimal fillPrice)
    {
        fillPrice = 0;
        if (order.Status is not (OrderStatus.Accepted or OrderStatus.PartiallyFilled))
        {
            return false;
        }

        return order.Side switch
        {
            OrderSide.Buy => TryMatchBuy(order, trade, options, out fillPrice),
            OrderSide.Sell => TryMatchSell(order, trade, options, out fillPrice),
            _ => false,
        };
    }

    private static bool TryMatchBuy(Order order, TradeTick trade, BacktestFillOptions options, out decimal fillPrice)
    {
        fillPrice = 0;
        var tradePrice = trade.Price.Value;
        if (order.OrderType == OrderType.Market)
        {
            fillPrice = tradePrice + options.SlippagePoints;
            return true;
        }

        if (order.OrderType != OrderType.Limit || order.LimitPrice is null)
        {
            return false;
        }

        var limit = order.LimitPrice.Value.Value;
        if (tradePrice > limit)
        {
            return false;
        }

        fillPrice = tradePrice < limit ? tradePrice : limit;
        return true;
    }

    private static bool TryMatchSell(Order order, TradeTick trade, BacktestFillOptions options, out decimal fillPrice)
    {
        fillPrice = 0;
        var tradePrice = trade.Price.Value;
        if (order.OrderType == OrderType.Market)
        {
            fillPrice = tradePrice - options.SlippagePoints;
            return true;
        }

        if (order.OrderType != OrderType.Limit || order.LimitPrice is null)
        {
            return false;
        }

        var limit = order.LimitPrice.Value.Value;
        if (tradePrice < limit)
        {
            return false;
        }

        fillPrice = tradePrice > limit ? tradePrice : limit;
        return true;
    }
}