namespace QuantTrading.Charts.Settings;

using System.Text.Json;
using System.Text.Json.Nodes;
using QuantTrading.Application;

public sealed class DesktopSettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly DesktopConfigLayout _layout;

    public DesktopSettingsService(DesktopConfigLayout layout)
    {
        _layout = layout ?? throw new ArgumentNullException(nameof(layout));
        _layout.SeedFromRepositoryIfMissing();
    }

    public DesktopConfigLayout Layout => _layout;

    public object GetManifest()
    {
        var liveErrors = DesktopSettingsValidation.CollectLiveStartupErrors(
            _layout.BrokersPath,
            _layout.AccountsPath,
            ResolveInstrumentsPath(),
            _layout.RiskLimitsPath,
            _layout.RuntimePath,
            _layout.CatalogPath,
            _layout.ReconciliationPath);

        return new
        {
            rootDirectory = _layout.RootDirectory,
            documents = new[]
            {
                "brokers",
                "accounts",
                "runtime",
                "catalog",
                "risk",
                "reconciliation",
                "instruments",
                "backtest.profile",
            },
            liveReady = liveErrors.Count == 0,
            liveErrors,
        };
    }

    public string ReadDocument(string document)
    {
        var path = _layout.ResolveDocumentPath(document);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Settings document '{document}' was not found.", path);
        }

        return File.ReadAllText(path);
    }

    public void WriteDocument(string document, string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        ValidateJsonObject(json);
        ValidateDocument(document, json);

        var path = _layout.ResolveDocumentPath(document);
        if (string.Equals(document, "instruments", StringComparison.Ordinal)
            && _layout.IsRepositoryInstrumentsPath(path))
        {
            throw new InvalidOperationException("Refusing to write the repository instruments.taifex.json file.");
        }

        if (string.Equals(document, "catalog", StringComparison.Ordinal))
        {
            json = EnsureCatalogDoesNotTargetRepositoryInstruments(json);
        }

        Directory.CreateDirectory(_layout.RootDirectory);
        File.WriteAllText(path, json);
    }

    public void ImportInstrumentsTemplate() => _layout.ImportInstrumentsTemplate();

    public string ResolveInstrumentsPath()
    {
        if (!File.Exists(_layout.CatalogPath))
        {
            return _layout.InstrumentsOverlayPath;
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(_layout.CatalogPath));
        if (!doc.RootElement.TryGetProperty("instrumentsConfigPath", out var prop)
            || prop.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(prop.GetString()))
        {
            return _layout.InstrumentsOverlayPath;
        }

        var configured = prop.GetString()!;
        var resolved = Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(_layout.RepoRoot, configured);
        if (_layout.IsRepositoryInstrumentsPath(resolved))
        {
            return _layout.InstrumentsOverlayPath;
        }

        return resolved;
    }

    public JsonObject ReadSecretsMetadata(string connectionRef, IDesktopSecretStore secrets)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionRef);
        ArgumentNullException.ThrowIfNull(secrets);
        return new JsonObject
        {
            ["connectionRef"] = connectionRef,
            ["hasUserId"] = secrets.Has(connectionRef, "UserId"),
            ["hasPassword"] = secrets.Has(connectionRef, "Password"),
            ["certPath"] = secrets.Get(connectionRef, "CertPath"),
            ["hasCertPassword"] = secrets.Has(connectionRef, "CertPassword"),
            ["hasApiKey"] = secrets.Has(connectionRef, "ApiKey"),
            ["hasApiSecret"] = secrets.Has(connectionRef, "ApiSecret"),
            ["hasApiAccountId"] = secrets.Has(connectionRef, "ApiAccountId"),
        };
    }

    public void WriteSecrets(string connectionRef, JsonElement body, IDesktopSecretStore secrets)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionRef);
        ArgumentNullException.ThrowIfNull(secrets);
        WriteSecretField(connectionRef, "UserId", body, secrets);
        WriteSecretField(connectionRef, "Password", body, secrets);
        WriteSecretField(connectionRef, "CertPath", body, secrets);
        WriteSecretField(connectionRef, "CertPassword", body, secrets);
        WriteSecretField(connectionRef, "ApiKey", body, secrets);
        WriteSecretField(connectionRef, "ApiSecret", body, secrets);
        WriteSecretField(connectionRef, "ApiAccountId", body, secrets);
    }

    private void ValidateDocument(string document, string json)
    {
        switch (document)
        {
            case "risk":
                var temp = Path.Combine(Path.GetTempPath(), $"owl-risk-{Guid.NewGuid():N}.json");
                try
                {
                    File.WriteAllText(temp, json);
                    DesktopSettingsValidation.ValidateRiskLimitsFile(temp);
                }
                finally
                {
                    if (File.Exists(temp))
                    {
                        File.Delete(temp);
                    }
                }

                break;
            case "instruments":
                ValidateInstrumentsDraft(json);
                break;
            case "runtime":
                ValidateRuntimeDraft(json);
                break;
            case "catalog":
                ValidateCatalogDraft(json);
                break;
            case "reconciliation":
                ValidateReconciliationDraft(json);
                break;
            case "brokers":
            case "accounts":
            case "backtest.profile":
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(document), document, "Unknown settings document.");
        }
    }

    private static void ValidateInstrumentsDraft(string json)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"owl-instruments-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(temp, json);
            var errors = DesktopSettingsValidation.ValidateInstrumentsFile(temp, requireVerifiedForLive: false);
            if (errors.Count > 0)
            {
                throw new InvalidDataException(string.Join(" ", errors));
            }
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    private static void ValidateRuntimeDraft(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("barTimestampConvention", out var convention)
            || convention.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(convention.GetString()))
        {
            throw new InvalidDataException("runtime.json requires barTimestampConvention.");
        }
    }

    private static void ValidateCatalogDraft(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("rootDirectory", out var root)
            || root.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(root.GetString()))
        {
            throw new InvalidDataException("catalog.json requires rootDirectory.");
        }
    }

    private static void ValidateReconciliationDraft(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("maxQueryAttempts", out _))
        {
            throw new InvalidDataException("execution-reconciliation.json requires maxQueryAttempts.");
        }
    }

    private string EnsureCatalogDoesNotTargetRepositoryInstruments(string json)
    {
        var node = JsonNode.Parse(json) as JsonObject
            ?? throw new InvalidDataException("catalog.json must be a JSON object.");
        var configured = node["instrumentsConfigPath"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(configured))
        {
            node["instrumentsConfigPath"] = _layout.InstrumentsOverlayPath;
            return node.ToJsonString(JsonOptions);
        }

        var resolved = Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(_layout.RepoRoot, configured);
        if (_layout.IsRepositoryInstrumentsPath(resolved))
        {
            throw new InvalidOperationException(
                "catalog.instrumentsConfigPath must point at the local instruments overlay, not the repository file.");
        }

        return json;
    }

    private static void ValidateJsonObject(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Settings documents must be JSON objects.");
        }
    }

    private static void WriteSecretField(
        string connectionRef,
        string field,
        JsonElement body,
        IDesktopSecretStore secrets)
    {
        var camel = char.ToLowerInvariant(field[0]) + field[1..];
        if (!TryGetString(body, field, out var value) && !TryGetString(body, camel, out value))
        {
            return;
        }

        if (string.IsNullOrEmpty(value))
        {
            secrets.Delete(connectionRef, field);
            return;
        }

        secrets.Set(connectionRef, field, value);
    }

    private static bool TryGetString(JsonElement body, string name, out string? value)
    {
        value = null;
        if (!body.TryGetProperty(name, out var prop))
        {
            return false;
        }

        if (prop.ValueKind == JsonValueKind.Null)
        {
            value = string.Empty;
            return true;
        }

        if (prop.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = prop.GetString();
        return true;
    }
}
