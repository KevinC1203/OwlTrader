namespace QuantTrading.Abstractions;

/// <summary>Startup and runtime venue reconciliation (ADR-008).</summary>
public interface IReconciliationService
{
    Task<ReconciliationResult> ReconcileStartupAsync(
        ReconciliationRequest request,
        CancellationToken cancellationToken);
}

public sealed record ReconciliationRequest
{
    public required int MaxQueryWindowDays { get; init; }

    public required IReadOnlyList<VenueOrderSnapshot> VenueOrders { get; init; }

    public required IReadOnlyList<JournalOrderState> JournalOrders { get; init; }
}

public sealed record VenueOrderSnapshot
{
    public required string ClientOrderId { get; init; }

    public required string Status { get; init; }

    public int LeavesQuantity { get; init; }
}

public sealed record JournalOrderState
{
    public required string ClientOrderId { get; init; }

    public required string Status { get; init; }

    public int LeavesQuantity { get; init; }
}

public sealed record ReconciliationResult
{
    public required bool Passed { get; init; }

    public required bool FailClosed { get; init; }

    public string? Reason { get; init; }

    public static ReconciliationResult Success() => new() { Passed = true, FailClosed = false };

    public static ReconciliationResult Failed(string reason) =>
        new() { Passed = false, FailClosed = true, Reason = reason };
}