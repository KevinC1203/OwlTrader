namespace QuantTrading.Application;

using System.Text.Json;
using System.Text.Json.Nodes;
using FubonNeo.Sdk;
using QuantTrading.Adapters.Fubon;
using QuantTrading.BrokerRouting;
using QuantTrading.Domain;

/// <summary>Writes Fubon Neo SDK login accounts into accounts.json for account-selector routing.</summary>
public static class FubonNeoAccountsSynchronizer
{
    public static IReadOnlyList<FubonNeoDiscoveredAccountSummary> SyncDiscoveredAccounts(
        string brokersJsonPath,
        string accountsJsonPath,
        BrokerClientId brokerClientId,
        string brokerDisplayName,
        IReadOnlyList<Account> discovered)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brokersJsonPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountsJsonPath);
        ArgumentNullException.ThrowIfNull(brokerClientId);
        ArgumentNullException.ThrowIfNull(discovered);
        if (discovered.Count == 0)
        {
            throw new InvalidOperationException("Fubon Neo login returned no accounts to register.");
        }

        var root = File.Exists(accountsJsonPath)
            ? JsonNode.Parse(File.ReadAllText(accountsJsonPath)) as JsonObject
            : new JsonObject();
        root ??= new JsonObject();
        var array = root["accounts"] as JsonArray ?? new JsonArray();
        RemoveAccountsForBroker(array, brokerClientId);
        foreach (var account in discovered)
        {
            var key = FubonNeoAccountKey.FromSdkAccount(account);
            var accountId = BuildAccountId(brokerClientId, key);
            var typeLabel = string.Equals(key.AccountType, "stock", StringComparison.OrdinalIgnoreCase)
                ? "證券"
                : "期貨";
            var display = $"{brokerDisplayName.Trim()} · {key.BranchNo}-{key.AccountNumber} ({typeLabel})";
            var assetClasses = string.Equals(key.AccountType, "stock", StringComparison.OrdinalIgnoreCase)
                ? new JsonArray("Stock")
                : new JsonArray("Future");
            array.Add(
                new JsonObject
                {
                    ["accountId"] = accountId,
                    ["displayName"] = display,
                    ["executionClientId"] = brokerClientId.Value,
                    ["dataClientId"] = brokerClientId.Value,
                    ["liveTradingEnabled"] = true,
                    ["allowedAssetClasses"] = assetClasses,
                    ["fubonBranchNo"] = key.BranchNo,
                    ["fubonAccountNumber"] = key.AccountNumber,
                    ["fubonAccountType"] = key.AccountType,
                });
        }

        root["accounts"] = array;
        File.WriteAllText(
            accountsJsonPath,
            root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        _ = BrokerConfigDocuments.LoadRequired(brokersJsonPath, accountsJsonPath);
        return FubonNeoLoginAccounts.ToSummaries(discovered, brokerDisplayName);
    }

    private static string BuildAccountId(BrokerClientId brokerClientId, FubonNeoAccountKey key)
    {
        static string Sanitize(string value) =>
            string.Concat(value.Select(c => char.IsLetterOrDigit(c) ? c : '-'));

        return $"{brokerClientId.Value}-{Sanitize(key.BranchNo)}-{Sanitize(key.AccountNumber)}-{Sanitize(key.AccountType)}";
    }

    private static void RemoveAccountsForBroker(JsonArray accounts, BrokerClientId brokerClientId)
    {
        for (var i = accounts.Count - 1; i >= 0; i--)
        {
            var node = accounts[i] as JsonObject;
            var exec = node?["executionClientId"]?.GetValue<string>();
            if (string.Equals(exec, brokerClientId.Value, StringComparison.OrdinalIgnoreCase))
            {
                accounts.RemoveAt(i);
            }
        }
    }
}