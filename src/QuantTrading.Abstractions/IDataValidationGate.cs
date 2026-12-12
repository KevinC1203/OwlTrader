namespace QuantTrading.Abstractions;

using QuantTrading.Domain;

/// <summary>Pre-backtest / catalog validation gate (ADR-010).</summary>
public interface IDataValidationGate
{
    DataValidationReport ValidateBars(IReadOnlyList<Bar> bars);
}

public sealed record DataValidationReport
{
    public required IReadOnlyList<DataValidationIssue> Issues { get; init; }

    public bool HasErrors => Issues.Any(i => i.Severity == DataValidationSeverity.Error);

    public bool HasWarnings => Issues.Any(i => i.Severity == DataValidationSeverity.Warning);
}

public sealed record DataValidationIssue
{
    public required DataValidationSeverity Severity { get; init; }

    public required string Code { get; init; }

    public required string Message { get; init; }
}

public enum DataValidationSeverity
{
    Warning = 0,
    Error = 1,
}