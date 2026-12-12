namespace QuantTrading.Backtest;

using QuantTrading.Domain;

public sealed class SimulatedVenue
{
    private readonly List<QueuedOrder> _queue = new();

    public void RegisterAcceptedOrder(Order order, int submittedTradeIndex) =>
        _queue.Add(new QueuedOrder(order, submittedTradeIndex));

    public IReadOnlyList<SimulatedFill> MatchTrade(
        int tradeIndex,
        TradeTick trade,
        BacktestFillOptions options)
    {
        var fills = new List<SimulatedFill>();
        for (var i = _queue.Count - 1; i >= 0; i--)
        {
            var queued = _queue[i];
            if (queued.SubmittedTradeIndex >= tradeIndex)
            {
                continue;
            }

            if (!TickFillMatcher.TryMatch(queued.Order, trade, options, out var price))
            {
                continue;
            }

            fills.Add(new SimulatedFill(queued.Order.OrderId, price, queued.Order.LeavesQuantity.Value));
            _queue.RemoveAt(i);
        }

        return fills;
    }

    private sealed record QueuedOrder(Order Order, int SubmittedTradeIndex);
}

public sealed record SimulatedFill(OrderId OrderId, decimal Price, decimal Quantity);