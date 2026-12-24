namespace QuantTrading.Charts;

using QuantTrading.Domain;
using QuantTrading.Strategy.Live;

internal static class ChartLiveKernelOrderFill
{
    public static StrategyOrderSubmitResult Resolve(Order? order, Quantity requestedQuantity)
    {
        if (order is null)
        {
            return StrategyOrderSubmitResult.Unconfirmed(
                "ORDER_NOT_FOUND",
                "Order was accepted by the gateway but was not found in the trading kernel; fill quantity is unknown.");
        }

        var filled = order.FilledQuantity.Value;
        if (filled <= 0m && order.Status is OrderStatus.Accepted or OrderStatus.PartiallyFilled or OrderStatus.Submitted)
        {
            filled = order.FilledQuantity.Value;
        }

        if (filled <= 0m)
        {
            return StrategyOrderSubmitResult.Failure("NO_FILL", "Order was accepted but reported zero fill quantity.");
        }

        return StrategyOrderSubmitResult.Success(filled);
    }
}