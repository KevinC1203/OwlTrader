namespace QuantTrading.Domain;

public sealed record RiskCheckResult
{
    public required bool IsAccepted { get; init; }

    public string? RejectionCode { get; init; }

    public string? Reason { get; init; }

    public string? LimitIdentifier { get; init; }

    public required UtcNanoseconds ValidationTimestamp { get; init; }

    public static RiskCheckResult Accept(UtcNanoseconds validatedAt) =>
        new() { IsAccepted = true, ValidationTimestamp = validatedAt };

    public static RiskCheckResult Reject(
        string rejectionCode,
        string reason,
        UtcNanoseconds validatedAt,
        string? limitIdentifier = null) =>
        new()
        {
            IsAccepted = false,
            RejectionCode = rejectionCode,
            Reason = reason,
            LimitIdentifier = limitIdentifier,
            ValidationTimestamp = validatedAt,
        };
}