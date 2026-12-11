namespace QuantTrading.Backtest;

using QuantTrading.Domain;

public static class BarFillMatcher
{
    public static bool TryMatch(
        Order order,
        Bar bar,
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
            OrderSide.Buy => TryMatchBuy(order, bar, options, out fillPrice),
            OrderSide.Sell => TryMatchSell(order, bar, options, out fillPrice),
            _ => false,
        };
    }

    private static bool TryMatchBuy(Order order, Bar bar, BacktestFillOptions options, out decimal fillPrice)
    {
        fillPrice = 0;
        if (order.OrderType == OrderType.Market)
        {
            fillPrice = bar.Open.Value + options.SlippagePoints;
            return true;
        }

        if (order.OrderType != OrderType.Limit || order.LimitPrice is null)
        {
            return false;
        }

        var limit = order.LimitPrice.Value.Value;
        if (bar.Open.Value < limit)
        {
            fillPrice = bar.Open.Value;
            return true;
        }

        if (bar.Low.Value < limit)
        {
            fillPrice = limit;
            return true;
        }

        return false;
    }

    private static bool TryMatchSell(Order order, Bar bar, BacktestFillOptions options, out decimal fillPrice)
    {
        fillPrice = 0;
        if (order.OrderType == OrderType.Market)
        {
            fillPrice = bar.Open.Value - options.SlippagePoints;
            return true;
        }

        if (order.OrderType != OrderType.Limit || order.LimitPrice is null)
        {
            return false;
        }

        var limit = order.LimitPrice.Value.Value;
        if (bar.Open.Value > limit)
        {
            fillPrice = bar.Open.Value;
            return true;
        }

        if (bar.High.Value > limit)
        {
            fillPrice = limit;
            return true;
        }

        return false;
    }
}