namespace QuantTrading.DataValidation;

public sealed record TickSeriesValidationIssue(string Code, string Message, int? BarIndex = null);

public sealed class TickSeriesValidationReport
{
    public TickSeriesValidationReport(IReadOnlyList<TickSeriesValidationIssue> issues)
    {
        Issues = issues ?? throw new ArgumentNullException(nameof(issues));
    }

    public IReadOnlyList<TickSeriesValidationIssue> Issues { get; }

    public bool HasBlockingIssues => Issues.Count > 0;
}