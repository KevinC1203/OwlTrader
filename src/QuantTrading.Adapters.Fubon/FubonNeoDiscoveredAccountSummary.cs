namespace QuantTrading.Adapters.Fubon;

/// <summary>Non-secret account row returned after Fubon Neo login (for UI / API).</summary>
public sealed record FubonNeoDiscoveredAccountSummary(
    string Name,
    string BranchNo,
    string AccountNumber,
    string AccountType,
    string SummaryLabel);