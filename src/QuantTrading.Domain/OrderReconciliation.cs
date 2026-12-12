namespace QuantTrading.Domain;

/// <summary>Terminal or working state reconciled from broker query (REQ-002 §5, EVENT_SPEC §6).</summary>
public enum OrderReconciliationTarget
{
    WorkingAccepted = 0,
    WorkingPartiallyFilled = 1,
    Filled = 2,
    Canceled = 3,
    Rejected = 4,
}

/// <summary>Normalized broker order row for reconciliation (adapter-owned mapping).</summary>
public sealed record BrokerOrderSnapshot
{
    public required ClientOrderId ClientOrderId { get; init; }

    public required int BrokerStatus { get; init; }

    public required decimal BrokerFilledLot { get; init; }

    public decimal? BrokerOrderLot { get; init; }

    public string? ErrorMessage { get; init; }
}

/// <summary>Bounded Unknown-order query policy (REQ-002 §5; load from execution-reconciliation.json).</summary>
public sealed record ExecutionReconciliationOptions
{
    public required int MaxQueryAttempts { get; init; }

    public required IReadOnlyList<int> QueryIntervalMs { get; init; }

    public required int EscalateToManualAfterAttempts { get; init; }

    public required int FilledHistoryMaxDays { get; init; }

    /// <summary>Signed governance default (2026-12-12).</summary>
    public static ExecutionReconciliationOptions GovernanceDefault { get; } = new()
    {
        MaxQueryAttempts = 3,
        QueryIntervalMs = [500, 1000, 2000],
        EscalateToManualAfterAttempts = 3,
        FilledHistoryMaxDays = 2,
    };
}