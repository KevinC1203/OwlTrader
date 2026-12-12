namespace QuantTrading.DataValidation;

public sealed record BarSeriesValidationIssue(
    string Code,
    string Message,
    int? BarIndex = null);

public sealed class BarSeriesValidationReport
{
    public BarSeriesValidationReport(IReadOnlyList<BarSeriesValidationIssue> issues)
    {
        Issues = issues;
        HasErrors = issues.Any(i => i.Code.StartsWith("ERR_", StringComparison.Ordinal));
    }

    public IReadOnlyList<BarSeriesValidationIssue> Issues { get; }

    public bool HasErrors { get; }
}