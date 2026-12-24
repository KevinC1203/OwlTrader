namespace QuantTrading.Adapters.Fubon;

/// <summary>Credentials and account routing for Fubon Neo API (no defaults — refuse if incomplete).</summary>
public sealed class FubonNeoConnectionOptions
{
    public string? UserId { get; init; }

    public string? Password { get; init; }

    public string? CertPath { get; init; }

    public string? CertPassword { get; init; }

    public string? ApiKey { get; init; }

    /// <summary>Legacy desktop/env field — not used by Fubon Neo SDK 2.5.0 API-key login.</summary>
    public string? ApiSecret { get; init; }

    /// <summary>Legacy desktop/env field — not used by Fubon Neo SDK 2.5.0 API-key login.</summary>
    public string? ApiAccountId { get; init; }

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

        var certLogin = !string.IsNullOrWhiteSpace(UserId)
            && !string.IsNullOrWhiteSpace(Password)
            && !string.IsNullOrWhiteSpace(CertPath)
            && !string.IsNullOrWhiteSpace(CertPassword);
        var apiLogin = !string.IsNullOrWhiteSpace(ApiKey)
            && !string.IsNullOrWhiteSpace(CertPath);
        if (!certLogin && !apiLogin)
        {
            throw new InvalidOperationException(
                "Fubon login requires either certificate (user/password/cert) or API key login (user id, api key, cert path).");
        }

        if (apiLogin && string.IsNullOrWhiteSpace(UserId))
        {
            throw new InvalidOperationException("Fubon API-key login requires UserId (personal id).");
        }
    }
}