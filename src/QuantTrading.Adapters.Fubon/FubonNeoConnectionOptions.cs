namespace QuantTrading.Adapters.Fubon;

/// <summary>Credentials and account routing for Fubon Neo API (no defaults — refuse if incomplete).</summary>
public sealed class FubonNeoConnectionOptions
{
    public string? UserId { get; init; }

    public string? Password { get; init; }

    public string? CertPath { get; init; }

    public string? CertPassword { get; init; }

    public string? ApiKey { get; init; }

    public string? ApiSecret { get; init; }

    public string? ApiAccountId { get; init; }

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
            && !string.IsNullOrWhiteSpace(ApiSecret)
            && !string.IsNullOrWhiteSpace(ApiAccountId);
        if (!certLogin && !apiLogin)
        {
            throw new InvalidOperationException(
                "Fubon login requires either certificate (user/password/cert) or API key credentials.");
        }
    }
}