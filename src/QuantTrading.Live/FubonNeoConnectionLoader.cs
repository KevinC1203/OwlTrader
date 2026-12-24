namespace QuantTrading.Live;

using QuantTrading.Adapters.Fubon;
using QuantTrading.Domain;

/// <summary>Loads Fubon Neo credentials from environment variables (never from source control).</summary>
public static class FubonNeoConnectionLoader
{
    public static IReadOnlyDictionary<BrokerClientId, FubonNeoConnectionOptions> LoadRequiredForBrokers(
        IEnumerable<BrokerClientId> brokerClientIds)
    {
        var map = new Dictionary<BrokerClientId, FubonNeoConnectionOptions>();
        foreach (var id in brokerClientIds)
        {
            map[id] = LoadRequired(id);
        }

        return map;
    }

    public static FubonNeoConnectionOptions LoadRequired(BrokerClientId clientId)
    {
        var prefix = EnvPrefix(clientId);
        var loginModeRaw = Env(prefix, "LOGIN_MODE");
        var options = new FubonNeoConnectionOptions
        {
            LoginMode = string.IsNullOrWhiteSpace(loginModeRaw)
                ? null
                : FubonNeoLoginModeResolver.Parse(loginModeRaw),
            UserId = Env(prefix, "USER_ID"),
            Password = Env(prefix, "PASSWORD"),
            CertPath = Env(prefix, "CERT_PATH"),
            CertPassword = Env(prefix, "CERT_PASSWORD"),
            ApiKey = Env(prefix, "API_KEY"),
            RealtimeWebSocketBaseUrl = Env(prefix, "REALTIME_WEBSOCKET_BASE_URL"),
            BranchNo = Required(prefix, "BRANCH_NO"),
            AccountNumber = Required(prefix, "ACCOUNT_NUMBER"),
            AccountName = Required(prefix, "ACCOUNT_NAME"),
            AccountType = Required(prefix, "ACCOUNT_TYPE"),
        };
        options.ValidateOrThrow();
        return options;
    }

    private static string EnvPrefix(BrokerClientId clientId)
    {
        var slug = clientId.Value
            .Replace("-", "_", StringComparison.Ordinal)
            .Replace(".", "_", StringComparison.Ordinal)
            .ToUpperInvariant();
        return $"FUBON_NEO_{slug}";
    }

    private static string? Env(string prefix, string suffix) =>
        Environment.GetEnvironmentVariable($"{prefix}_{suffix}");

    private static string Required(string prefix, string suffix) =>
        Env(prefix, suffix)
        ?? throw new InvalidOperationException(
            $"Missing environment variable {prefix}_{suffix} for Fubon Neo login.");
}