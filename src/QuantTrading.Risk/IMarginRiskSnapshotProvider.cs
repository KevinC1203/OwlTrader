namespace QuantTrading.Risk;

using QuantTrading.Domain;

/// <summary>Cached broker margin snapshot (REQ-004 §2.9 background poll).</summary>
public interface IMarginRiskSnapshotProvider
{
    MarginRiskSnapshot? TryGetSnapshot(AccountId accountId);
}

public sealed record MarginRiskSnapshot(
    decimal Equity,
    decimal EstimatedTotalMargin);