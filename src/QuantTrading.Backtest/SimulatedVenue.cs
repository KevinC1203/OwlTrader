namespace QuantTrading.Backtest;

using QuantTrading.Domain;

public sealed class SimulatedVenue
{
    private readonly List<QueuedOrder> _queue = new();

    public void RegisterAcceptedOrder(Order order, int submittedBarIndex) =>
        _queue.Add(new QueuedOrder(order, submittedBarIndex));

    public IReadOnlyList<SimulatedFill> MatchBar(int barIndex, Bar bar, BacktestFillOptions options)
    {
        var fills = new List<SimulatedFill>();
        for (var i = _queue.Count - 1; i >= 0; i--)
        {
            var queued = _queue[i];
            if (queued.SubmittedBarIndex >= barIndex)
            {
                continue;
            }

            if (!BarFillMatcher.TryMatch(queued.Order, bar, options, out var price))
            {
                continue;
            }

            fills.Add(new SimulatedFill(queued.Order.OrderId, price, queued.Order.LeavesQuantity.Value));
            _queue.RemoveAt(i);
        }

        return fills;
    }

    private sealed record QueuedOrder(Order Order, int SubmittedBarIndex);
}

public sealed record SimulatedFill(OrderId OrderId, decimal Price, decimal Quantity);