namespace QuantTrading.Adapters.Fubon;

/// <summary>Credentials and account routing for Fubon Neo API (no defaults — refuse if incomplete).</summary>
public sealed class FubonNeoConnectionOptions
{
    /// <summary>Explicit login path; when omitted, inferred from stored credentials for backward compatibility.</summary>
    public FubonNeoLoginMode? LoginMode { get; init; }

    public string? UserId { get; init; }

    public string? Password { get; init; }

    public string? CertPath { get; init; }

    public string? CertPassword { get; init; }

    public string? ApiKey { get; init; }

    /// <summary>Optional WebSocket base URL override (wss:// host); whitespace is ignored.</summary>
    public string? RealtimeWebSocketBaseUrl { get; init; }

    /// <summary>Optional legacy routing hint; login discovers authoritative accounts from SDK <c>data</c>.</summary>
    public string? BranchNo { get; init; }

    public string? AccountNumber { get; init; }

    public string? AccountName { get; init; }

    public string? AccountType { get; init; }

    /// <summary>
    /// Governance gate for live TAIFEX calendar spread orders (ADR-009 / REQ-014).
    /// Must remain <c>false</c> by default until ADR-009 is Accepted and REQ-014 is Approved.
    /// </summary>
    public bool EnableLiveCalendarSpreadOrders { get; init; }

    public void ValidateOrThrow() => ValidateCredentialsOrThrow();

    public void ValidateCredentialsOrThrow()
    {
        if (string.IsNullOrWhiteSpace(UserId)
            || string.IsNullOrWhiteSpace(CertPath)
            || string.IsNullOrWhiteSpace(CertPassword))
        {
            throw new InvalidOperationException(
                "Fubon login requires UserId, CertPath, and CertPassword for both password and API-key modes.");
        }

        var mode = FubonNeoLoginModeResolver.Resolve(this);
        switch (mode)
        {
            case FubonNeoLoginMode.Password:
                if (string.IsNullOrWhiteSpace(Password))
                {
                    throw new InvalidOperationException(
                        "Fubon password login requires UserId, Password, CertPath, and CertPassword.");
                }

                break;
            case FubonNeoLoginMode.ApiKey:
                if (string.IsNullOrWhiteSpace(ApiKey))
                {
                    throw new InvalidOperationException(
                        "Fubon API-key login requires UserId, ApiKey, CertPath, and CertPassword.");
                }

                break;
            default:
                throw new InvalidOperationException($"Unsupported Fubon login mode '{mode}'.");
        }
    }
}