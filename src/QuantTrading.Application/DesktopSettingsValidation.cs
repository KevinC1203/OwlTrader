namespace QuantTrading.Application;

using System.Text.Json;
using QuantTrading.BrokerRouting;
using QuantTrading.Risk;
using QuantTrading.TradingCalendar;

public static class DesktopSettingsValidation
{
    public static IReadOnlyList<string> ValidateInstrumentsFile(string instrumentsPath, bool requireVerifiedForLive)
    {
        var result = TaifexInstrumentConfigValidator.ValidateFile(instrumentsPath, requireVerifiedForLive);
        return result.IsValid ? [] : result.Errors;
    }

    public static void ValidateRiskLimitsFile(string path) => _ = RiskLimitsFile.LoadRequired(path);

    public static void ValidateBrokersAndAccounts(string brokersJsonPath, string accountsJsonPath) =>
        _ = BrokerConfigDocuments.LoadRequired(brokersJsonPath, accountsJsonPath);

    public static void ValidateRuntimeFile(string path)
    {
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"Runtime config not found: {path}");
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        RequireNonEmptyString(root, "barTimestampConvention");
        OptionalPositiveNumber(root, "marketDataMaxStalenessSeconds");
        OptionalPositiveNumber(root, "coreQueueLatencyWarnMs");
    }

    public static void ValidateCatalogFile(string path)
    {
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"Catalog config not found: {path}");
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        RequireNonEmptyString(root, "rootDirectory");
        RequireNonEmptyString(root, "instrumentsConfigPath");
    }

    public static void ValidateReconciliationFile(string path)
    {
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"Reconciliation config not found: {path}");
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        RequirePositiveNumber(root, "maxQueryAttempts");
        RequirePositiveNumber(root, "escalateToManualAfterAttempts");
        RequirePositiveNumber(root, "filledHistoryMaxDays");
        if (!root.TryGetProperty("queryIntervalMs", out var intervals) || intervals.ValueKind != JsonValueKind.Array
            || intervals.GetArrayLength() == 0)
        {
            throw new InvalidDataException("execution-reconciliation.json requires a non-empty queryIntervalMs array.");
        }
    }

    public static IReadOnlyList<string> CollectLiveStartupErrors(
        string brokersJsonPath,
        string accountsJsonPath,
        string instrumentsPath,
        string riskLimitsPath,
        string runtimePath,
        string catalogPath,
        string reconciliationPath,
        bool requireVerifiedForLive = true)
    {
        var errors = new List<string>();
        Try(errors, () => ValidateBrokersAndAccounts(brokersJsonPath, accountsJsonPath));
        errors.AddRange(ValidateInstrumentsFile(instrumentsPath, requireVerifiedForLive));
        Try(errors, () => ValidateRiskLimitsFile(riskLimitsPath));
        Try(errors, () => ValidateRuntimeFile(runtimePath));
        Try(errors, () => ValidateCatalogFile(catalogPath));
        Try(errors, () => ValidateReconciliationFile(reconciliationPath));
        return errors;
    }

    private static void Try(List<string> errors, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or FileNotFoundException or JsonException)
        {
            errors.Add(ex.Message);
        }
    }

    private static void RequireNonEmptyString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(prop.GetString()))
        {
            throw new InvalidDataException($"Required string '{name}' is missing or empty.");
        }
    }

    private static void RequirePositiveNumber(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Number
            || !prop.TryGetDecimal(out var value) || value <= 0)
        {
            throw new InvalidDataException($"Required positive number '{name}' is missing or invalid.");
        }
    }

    private static void OptionalPositiveNumber(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var prop) || prop.ValueKind == JsonValueKind.Null)
        {
            return;
        }

        if (prop.ValueKind != JsonValueKind.Number || !prop.TryGetDecimal(out var value) || value <= 0)
        {
            throw new InvalidDataException($"Optional positive number '{name}' is invalid.");
        }
    }
}
