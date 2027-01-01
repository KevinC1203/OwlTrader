namespace QuantTrading.BrokerRouting;

using System.Text.Json;
using QuantTrading.Domain;

public static class BrokerConfigDocuments
{
    public sealed record Loaded(
        IReadOnlyList<BrokerCapabilityDeclaration> Brokers,
        IReadOnlyList<TradingAccountBinding> Accounts);

    public static Loaded LoadRequired(string brokersJsonPath, string accountsJsonPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brokersJsonPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountsJsonPath);
        if (!File.Exists(brokersJsonPath))
        {
            throw new FileNotFoundException("Brokers config is required.", brokersJsonPath);
        }

        if (!File.Exists(accountsJsonPath))
        {
            throw new FileNotFoundException("Accounts config is required.", accountsJsonPath);
        }

        var brokers = ParseBrokers(File.ReadAllText(brokersJsonPath));
        var accounts = ParseAccounts(File.ReadAllText(accountsJsonPath));
        return new Loaded(brokers, accounts);
    }

    private static IReadOnlyList<BrokerCapabilityDeclaration> ParseBrokers(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("brokers", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("brokers.json must contain a brokers array.");
        }

        var list = new List<BrokerCapabilityDeclaration>();
        foreach (var element in array.EnumerateArray())
        {
            list.Add(new BrokerCapabilityDeclaration
            {
                ClientId = new BrokerClientId(RequireString(element, "clientId")),
                Adapter = RequireString(element, "adapter"),
                Venue = RequireString(element, "venue"),
                SupportsMarginQuery = RequireBool(element, "supportsMarginQuery"),
                SupportsSequenceGapDetection = RequireBool(element, "supportsSequenceGapDetection"),
                FilledHistoryMaxDays = RequireInt(element, "filledHistoryMaxDays"),
                ReportedOrderRatePerSecond = RequireInt(element, "reportedOrderRatePerSecond"),
                ReportedAccountQueryRatePerSecond = RequireInt(element, "reportedAccountQueryRatePerSecond"),
            });
        }

        if (list.Count == 0)
        {
            throw new InvalidOperationException("brokers.json must declare at least one broker.");
        }

        return list;
    }

    private static IReadOnlyList<TradingAccountBinding> ParseAccounts(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("accounts", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("accounts.json must contain an accounts array.");
        }

        var list = new List<TradingAccountBinding>();
        foreach (var element in array.EnumerateArray())
        {
            list.Add(new TradingAccountBinding
            {
                AccountId = new AccountId(RequireString(element, "accountId")),
                DisplayName = RequireString(element, "displayName"),
                ExecutionClientId = new BrokerClientId(RequireString(element, "executionClientId")),
                DataClientId = new BrokerClientId(RequireString(element, "dataClientId")),
                LiveTradingEnabled = RequireBool(element, "liveTradingEnabled"),
                RiskLimitsRef = TryGetOptionalString(element, "riskLimitsRef"),
                AllowedAssetClasses = ParseAllowedAssetClasses(element),
                FubonBranchNo = TryGetOptionalString(element, "fubonBranchNo"),
                FubonAccountNumber = TryGetOptionalString(element, "fubonAccountNumber"),
                FubonAccountType = TryGetOptionalString(element, "fubonAccountType"),
            });
        }

        if (list.Count == 0)
        {
            throw new InvalidOperationException("accounts.json must declare at least one account.");
        }

        return list;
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

    private static bool RequireBool(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var prop) || prop.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new InvalidOperationException($"Required boolean property '{name}' is missing.");
        }

        return prop.GetBoolean();
    }

    private static int RequireInt(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var prop) || !prop.TryGetInt32(out var value))
        {
            throw new InvalidOperationException($"Required integer property '{name}' is missing or invalid.");
        }

        return value;
    }

    private static IReadOnlyList<AssetClass> ParseAllowedAssetClasses(JsonElement element)
    {
        if (!element.TryGetProperty("allowedAssetClasses", out var prop) || prop.ValueKind != JsonValueKind.Array)
        {
            return [AssetClass.Future];
        }

        var list = new List<AssetClass>();
        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                throw new InvalidOperationException("allowedAssetClasses entries must be strings.");
            }

            var raw = item.GetString();
            if (!Enum.TryParse<AssetClass>(raw, ignoreCase: true, out var parsed))
            {
                throw new InvalidOperationException($"Unknown asset class '{raw}'.");
            }

            list.Add(parsed);
        }

        return list.Count == 0 ? [AssetClass.Future] : list;
    }

    private static string? TryGetOptionalString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var prop) || prop.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (prop.ValueKind != JsonValueKind.String)
        {
            throw new InvalidOperationException($"Property '{name}' must be a string or null.");
        }

        var value = prop.GetString();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}