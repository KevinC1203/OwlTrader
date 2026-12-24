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

    public required string BranchNo { get; init; }

    public required string AccountNumber { get; init; }

    public required string AccountName { get; init; }

    public required string AccountType { get; init; }

    public void ValidateOrThrow()
    {
        if (string.IsNullOrWhiteSpace(BranchNo)
            || string.IsNullOrWhiteSpace(AccountNumber)
            || string.IsNullOrWhiteSpace(AccountName)
            || string.IsNullOrWhiteSpace(AccountType))
        {
            throw new InvalidOperationException("Fubon account identifiers are required.");
        }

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