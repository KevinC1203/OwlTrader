namespace QuantTrading.Application;

using System.Text.Json;
using QuantTrading.Adapters.Fubon;
using QuantTrading.BrokerRouting;
using QuantTrading.Domain;
using QuantTrading.Live;

public static class DesktopFubonCredentialAssembler
{
    public static IReadOnlyDictionary<BrokerClientId, FubonNeoConnectionOptions>? BuildFromLocalConfig(
        string brokersJsonPath,
        string accountsJsonPath,
        Func<string, string, string?> readSecret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brokersJsonPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountsJsonPath);
        ArgumentNullException.ThrowIfNull(readSecret);

        using var brokersDoc = JsonDocument.Parse(File.ReadAllText(brokersJsonPath));
        if (!brokersDoc.RootElement.TryGetProperty("brokers", out var brokers) || brokers.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("brokers.json must contain a brokers array.");
        }

        var map = new Dictionary<BrokerClientId, FubonNeoConnectionOptions>();
        foreach (var broker in brokers.EnumerateArray())
        {
            var adapter = broker.TryGetProperty("adapter", out var adapterEl) ? adapterEl.GetString() : null;
            if (string.Equals(adapter, "example", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var clientId = RequireString(broker, "clientId");
            var connectionRef = broker.TryGetProperty("connectionRef", out var refEl) ? refEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(connectionRef))
            {
                throw new InvalidOperationException($"Broker '{clientId}' requires connectionRef.");
            }

            map[new BrokerClientId(clientId)] = BuildOne(broker, connectionRef, clientId, readSecret);
        }

        _ = accountsJsonPath;
        return map.Count == 0 ? null : map;
    }

    public static FubonNeoConnectionOptions BuildForConnectionRef(
        string brokersJsonPath,
        string connectionRef,
        Func<string, string, string?> readSecret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brokersJsonPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionRef);
        ArgumentNullException.ThrowIfNull(readSecret);

        using var brokersDoc = JsonDocument.Parse(File.ReadAllText(brokersJsonPath));
        if (!brokersDoc.RootElement.TryGetProperty("brokers", out var brokers) || brokers.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("brokers.json must contain a brokers array.");
        }

        foreach (var broker in brokers.EnumerateArray())
        {
            var itemRef = broker.TryGetProperty("connectionRef", out var r) ? r.GetString() : null;
            if (!string.Equals(itemRef, connectionRef, StringComparison.Ordinal))
            {
                continue;
            }

            var clientId = RequireString(broker, "clientId");
            return BuildOne(broker, connectionRef, clientId, readSecret);
        }

        throw new InvalidOperationException($"No broker declares connectionRef '{connectionRef}'.");
    }

    private static FubonNeoConnectionOptions BuildOne(
        JsonElement broker,
        string connectionRef,
        string clientId,
        Func<string, string, string?> readSecret)
    {
        if (broker.TryGetProperty("fubonAccount", out var account) && account.ValueKind == JsonValueKind.Object)
        {
            var loginModeRaw = account.TryGetProperty("loginMode", out var modeEl) ? modeEl.GetString() : null;
            var options = new FubonNeoConnectionOptions
            {
                LoginMode = string.IsNullOrWhiteSpace(loginModeRaw)
                    ? null
                    : FubonNeoLoginModeResolver.Parse(loginModeRaw),
                UserId = readSecret(connectionRef, "UserId"),
                Password = readSecret(connectionRef, "Password"),
                CertPath = readSecret(connectionRef, "CertPath"),
                CertPassword = readSecret(connectionRef, "CertPassword"),
                ApiKey = readSecret(connectionRef, "ApiKey"),
                BranchNo = TryOptionalString(account, "branchNo"),
                AccountNumber = TryOptionalString(account, "accountNumber"),
                AccountName = TryOptionalString(account, "accountName"),
                AccountType = TryOptionalString(account, "accountType"),
            };
            options.ValidateCredentialsOrThrow();
            return options;
        }

        if (string.Equals(connectionRef, "environment", StringComparison.OrdinalIgnoreCase))
        {
            return FubonNeoConnectionLoader.LoadRequired(new BrokerClientId(clientId));
        }

        throw new InvalidOperationException(
            $"Broker '{clientId}' requires fubonAccount identifiers or connectionRef 'environment'.");
    }

    private static string? TryOptionalString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = prop.GetString();
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string RequireString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(prop.GetString()))
        {
            throw new InvalidOperationException($"Required string property '{name}' is missing or empty.");
        }

        return prop.GetString()!;
    }
}
