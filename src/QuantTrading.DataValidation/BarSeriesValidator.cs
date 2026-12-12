namespace QuantTrading.DataValidation;

using QuantTrading.Domain;

/// <summary>Minimum bar-series checks (ARCHITECTURE §4.16).</summary>
public static class BarSeriesValidator
{
    public static BarSeriesValidationReport Validate(IReadOnlyList<Bar> bars)
    {
        ArgumentNullException.ThrowIfNull(bars);
        var issues = new List<BarSeriesValidationIssue>();
        if (bars.Count == 0)
        {
            issues.Add(new("ERR_EMPTY_SERIES", "Bar series is empty."));
            return new BarSeriesValidationReport(issues);
        }

        for (var i = 0; i < bars.Count; i++)
        {
            var bar = bars[i];
            if (bar.Open.Value <= 0 || bar.High.Value <= 0 || bar.Low.Value <= 0 || bar.Close.Value <= 0)
            {
                issues.Add(new("ERR_NON_POSITIVE_PRICE", "Bar contains non-positive OHLC.", i));
            }

            if (bar.High.Value < bar.Low.Value)
            {
                issues.Add(new("ERR_HIGH_LOW", "Bar high is below low.", i));
            }

            if (i > 0 && bars[i - 1].EndTimestamp.Value > bar.EndTimestamp.Value)
            {
                issues.Add(new("ERR_OUT_OF_ORDER", "Bar end timestamps are out of order.", i));
            }

            if (i > 0 && bars[i - 1].EndTimestamp.Value == bar.EndTimestamp.Value)
            {
                issues.Add(new("ERR_DUPLICATE_TIMESTAMP", "Duplicate bar end timestamp.", i));
            }
        }

        return new BarSeriesValidationReport(issues);
    }
}