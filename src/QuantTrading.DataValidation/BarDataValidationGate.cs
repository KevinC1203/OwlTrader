namespace QuantTrading.DataValidation;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class BarDataValidationGate : IDataValidationGate
{
    public DataValidationReport ValidateBars(IReadOnlyList<Bar> bars)
    {
        var issues = new List<DataValidationIssue>();
        if (bars.Count == 0)
        {
            return new DataValidationReport { Issues = issues };
        }

        for (var i = 0; i < bars.Count; i++)
        {
            var bar = bars[i];
            if (bar.Open.Value <= 0 || bar.High.Value <= 0 || bar.Low.Value <= 0 || bar.Close.Value <= 0)
            {
                issues.Add(new DataValidationIssue
                {
                    Severity = DataValidationSeverity.Error,
                    Code = "BAR_INVALID_PRICE",
                    Message = $"Bar at index {i} has non-positive OHLC.",
                });
            }

            if (bar.High.Value < bar.Low.Value)
            {
                issues.Add(new DataValidationIssue
                {
                    Severity = DataValidationSeverity.Error,
                    Code = "BAR_HIGH_LT_LOW",
                    Message = $"Bar at index {i} has High < Low.",
                });
            }

            if (i > 0)
            {
                var prev = bars[i - 1];
                if (bar.InstrumentId.Value != prev.InstrumentId.Value)
                {
                    continue;
                }

                if (bar.EndTimestamp.Value < prev.EndTimestamp.Value)
                {
                    issues.Add(new DataValidationIssue
                    {
                        Severity = DataValidationSeverity.Error,
                        Code = "BAR_TIME_ORDER",
                        Message = $"Bar at index {i} ends before previous bar for same instrument.",
                    });
                }
                else if (bar.EndTimestamp.Value == prev.EndTimestamp.Value)
                {
                    issues.Add(new DataValidationIssue
                    {
                        Severity = DataValidationSeverity.Error,
                        Code = "BAR_DUPLICATE_END",
                        Message = $"Duplicate bar end timestamp at index {i}.",
                    });
                }
            }
        }

        return new DataValidationReport { Issues = issues };
    }
}