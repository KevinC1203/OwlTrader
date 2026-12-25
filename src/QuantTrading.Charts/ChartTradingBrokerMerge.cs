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
            var mapped = ChartOrderMapper.ToChartOrderRow(row, exchange);
            var id = mapped.Id;
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            if (merged.TryGetValue(id, out var existing))
            {
                merged[id] = existing with
                {
                    OrderNo = mapped.OrderNo ?? existing.OrderNo,
                    MarketTypeDisplay = mapped.MarketTypeDisplay ?? existing.MarketTypeDisplay,
                    OrderTypeDisplay = mapped.OrderTypeDisplay ?? existing.OrderTypeDisplay,
                    PriceConditionDisplay = mapped.PriceConditionDisplay ?? existing.PriceConditionDisplay,
                    AfterLot = mapped.AfterLot ?? existing.AfterLot,
                    FilledLot = mapped.FilledLot ?? existing.FilledLot,
                    RemainingLot = mapped.RemainingLot ?? existing.RemainingLot,
                    LastTime = mapped.LastTime ?? existing.LastTime,
                    ErrorMessage = mapped.ErrorMessage ?? existing.ErrorMessage,
                    Status = mapped.Status,
                    Qty = mapped.Qty,
                    Price = mapped.Price ?? existing.Price,
                };
            }
            else
            {
                merged[id] = mapped;
            }
        }

        return merged.Values.OrderByDescending(o => o.LastTime ?? o.Id, StringComparer.Ordinal).ToList();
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