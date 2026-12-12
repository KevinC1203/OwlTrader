namespace QuantTrading.DataValidation;

using QuantTrading.Domain;

/// <summary>Minimum trade-tick series checks (ARCHITECTURE §4.16).</summary>
public static class TickSeriesValidator
{
    public static TickSeriesValidationReport Validate(IReadOnlyList<TradeTick> ticks)
    {
        ArgumentNullException.ThrowIfNull(ticks);
        var issues = new List<TickSeriesValidationIssue>();
        if (ticks.Count == 0)
        {
            issues.Add(new("ERR_EMPTY_SERIES", "Tick series is empty."));
            return new TickSeriesValidationReport(issues);
        }

        for (var i = 0; i < ticks.Count; i++)
        {
            var tick = ticks[i];
            if (tick.Price.Value <= 0)
            {
                issues.Add(new("ERR_NON_POSITIVE_PRICE", "Tick price must be positive.", i));
            }

            if (tick.Quantity.Value <= 0)
            {
                issues.Add(new("ERR_NON_POSITIVE_QUANTITY", "Tick quantity must be positive.", i));
            }

            if (i > 0 && ticks[i - 1].EventTimestamp.Value > tick.EventTimestamp.Value)
            {
                issues.Add(new("ERR_OUT_OF_ORDER", "Tick event timestamps are out of order.", i));
            }

            if (i > 0 && ticks[i - 1].EventTimestamp.Value == tick.EventTimestamp.Value)
            {
                issues.Add(new("ERR_DUPLICATE_TIMESTAMP", "Duplicate tick event timestamp.", i));
            }
        }

        return new TickSeriesValidationReport(issues);
    }
}