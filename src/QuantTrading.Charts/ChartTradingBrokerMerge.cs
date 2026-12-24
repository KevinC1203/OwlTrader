namespace QuantTrading.Charts;

using QuantTrading.Domain;
using QuantTrading.Execution;

public static class ChartTradingBrokerMerge
{
    public static IReadOnlyList<ChartOrderRowDto> MergeOrders(
        IReadOnlyList<ChartOrderRowDto> local,
        IReadOnlyList<BrokerWorkingOrderSnapshot> broker,
        string exchange)
    {
        var merged = new Dictionary<string, ChartOrderRowDto>(StringComparer.Ordinal);
        foreach (var row in local)
        {
            merged[row.Id] = row;
        }

        foreach (var row in broker)
        {
            var id = row.ClientOrderId?.Value ?? row.BrokerOrderKey;
            if (string.IsNullOrWhiteSpace(id) || merged.ContainsKey(id))
            {
                continue;
            }

            merged[id] = new ChartOrderRowDto(
                Id: id,
                ClientToken: row.ClientOrderId?.Value,
                Symbol: row.InstrumentId.Value,
                Exchange: exchange,
                Side: row.Side == OrderSide.Buy ? "BUY" : "SELL",
                Type: row.Type,
                Status: row.Status,
                Qty: row.LeavesQuantity,
                Price: row.LimitPrice);
        }

        return merged.Values.OrderByDescending(o => o.Id, StringComparer.Ordinal).ToList();
    }

    public static IReadOnlyList<ChartFillRowDto> MergeFills(
        IReadOnlyList<ChartFillRowDto> local,
        IReadOnlyList<Fill> brokerFills,
        string exchange)
    {
        var keys = new HashSet<string>(local.Select(f => f.Id), StringComparer.Ordinal);
        var merged = local.ToList();
        foreach (var fill in brokerFills)
        {
            var id = fill.FillId.Value;
            if (!keys.Add(id))
            {
                continue;
            }

            merged.Add(ChartOrderMapper.ToChartFillRow(fill, exchange));
        }

        return merged.OrderByDescending(f => f.UpdatedAtUtcNs).ToList();
    }
}