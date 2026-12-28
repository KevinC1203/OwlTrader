namespace QuantTrading.Charts.Settings;

using System.Text.Json;
using System.Text.Json.Nodes;
using QuantTrading.BrokerRouting;
using QuantTrading.Domain;

public sealed class BrokerProfileService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly DesktopConfigLayout _layout;
    private readonly IDesktopSecretStore _secrets;
    private readonly object _gate = new();
    private readonly Dictionary<string, BrokerProfileRuntimeState> _runtime = new(StringComparer.Ordinal);

    public BrokerProfileService(DesktopConfigLayout layout, IDesktopSecretStore secrets)
    {
        _layout = layout ?? throw new ArgumentNullException(nameof(layout));
        _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
        EnsureProfilesFile();
    }

    public IReadOnlyList<BrokerProfileStatusDto> ListStatuses()
    {
        lock (_gate)
        {
            var doc = LoadProfilesLocked();
            return doc.Profiles
                .Select(p => ToStatus(p, _runtime.TryGetValue(p.ProfileId, out var rt) ? rt : null))
                .ToList();
        }
    }

    public BrokerProfileEntry GetProfile(string profileId)
    {
        lock (_gate)
        {
            return RequireProfileLocked(profileId);
        }
    }

    public BrokerProfileStatusDto AddProfile(string adapterKind, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adapterKind);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        if (!string.Equals(adapterKind, BrokerAdapterKinds.FubonNeo, StringComparison.Ordinal)
            && !string.Equals(adapterKind, BrokerAdapterKinds.PaperTrader, StringComparison.Ordinal))
        {
            throw new ArgumentOutOfRangeException(nameof(adapterKind), adapterKind, "Unsupported adapter kind.");
        }

        lock (_gate)
        {
            var doc = LoadProfilesLocked();
            var profileId = Guid.NewGuid().ToString("N");
            var clientId = CreateUniqueClientIdLocked(adapterKind);
            var entry = new BrokerProfileEntry
            {
                ProfileId = profileId,
                DisplayName = displayName.Trim(),
                AdapterKind = adapterKind,
                ClientId = clientId,
                Enabled = true,
                PaperInitialBalance = adapterKind == BrokerAdapterKinds.PaperTrader ? "1000000" : null,
            };
            doc.Profiles.Add(entry);
            SaveProfilesLocked(doc);
            AppendBrokerAndAccountLocked(entry);
            return ToStatus(entry, null);
        }
    }

    public BrokerProfileStatusDto RenameProfile(string profileId, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        lock (_gate)
        {
            var doc = LoadProfilesLocked();
            var entry = RequireProfileInDocLocked(doc, profileId);
            entry.DisplayName = displayName.Trim();
            SaveProfilesLocked(doc);
            return ToStatus(entry, _runtime.GetValueOrDefault(profileId));
        }
    }

    public BrokerProfileStatusDto SetEnabled(string profileId, bool enabled)
    {
        lock (_gate)
        {
            var doc = LoadProfilesLocked();
            var entry = RequireProfileInDocLocked(doc, profileId);
            entry.Enabled = enabled;
            SaveProfilesLocked(doc);
            if (!enabled)
            {
                ClearRuntimeStateLocked(profileId, BrokerProfileConnectionState.Disabled);
            }

            return ToStatus(entry, _runtime.GetValueOrDefault(profileId));
        }
    }

    public void RemoveProfile(string profileId)
    {
        lock (_gate)
        {
            var doc = LoadProfilesLocked();
            var entry = RequireProfileInDocLocked(doc, profileId);
            if (_runtime.TryGetValue(profileId, out var rt)
                && rt.State is BrokerProfileConnectionState.Connected or BrokerProfileConnectionState.Connecting)
            {
                throw new InvalidOperationException("Disconnect the broker profile before removing it.");
            }

            doc.Profiles.RemoveAll(p => string.Equals(p.ProfileId, profileId, StringComparison.Ordinal));
            SaveProfilesLocked(doc);
            RemoveBrokerAndAccountsLocked(entry.ClientId);
            _runtime.Remove(profileId);
        }
    }

    public void MarkConnecting(string profileId)
    {
        lock (_gate)
        {
            SetRuntimeStateLocked(profileId, BrokerProfileConnectionState.Connecting, null);
        }
    }

    public void MarkConnected(string profileId)
    {
        lock (_gate)
        {
            SetRuntimeStateLocked(profileId, BrokerProfileConnectionState.Connected, null);
        }
    }

    public void MarkDisconnected(string profileId)
    {
        lock (_gate)
        {
            var entry = RequireProfileLocked(profileId);
            ClearRuntimeStateLocked(
                profileId,
                entry.Enabled ? BrokerProfileConnectionState.Disconnected : BrokerProfileConnectionState.Disabled);
        }
    }

    public void MarkError(string profileId, string message)
    {
        lock (_gate)
        {
            SetRuntimeStateLocked(profileId, BrokerProfileConnectionState.Error, message);
        }
    }

    public bool IsClientConnected(string clientId)
    {
        lock (_gate)
        {
            return _runtime.Values.Any(
                rt => string.Equals(rt.ClientId, clientId, StringComparison.OrdinalIgnoreCase)
                    && rt.State == BrokerProfileConnectionState.Connected);
        }
    }

    public string? FindProfileIdByClientId(string clientId)
    {
        lock (_gate)
        {
            var doc = LoadProfilesLocked();
            return doc.Profiles.FirstOrDefault(
                p => string.Equals(p.ClientId, clientId, StringComparison.OrdinalIgnoreCase))?.ProfileId;
        }
    }

    public BrokerProfileConnectionState GetConnectionState(string profileId)
    {
        lock (_gate)
        {
            var entry = RequireProfileLocked(profileId);
            if (!entry.Enabled)
            {
                return BrokerProfileConnectionState.Disabled;
            }

            return _runtime.TryGetValue(profileId, out var rt)
                ? rt.State
                : BrokerProfileConnectionState.Disconnected;
        }
    }

    public void SyncProfilesFromBrokersIfEmpty()
    {
        lock (_gate)
        {
            var doc = LoadProfilesLocked();
            if (doc.Profiles.Count > 0)
            {
                return;
            }

            if (!File.Exists(_layout.BrokersPath))
            {
                return;
            }

            using var brokersDoc = JsonDocument.Parse(File.ReadAllText(_layout.BrokersPath));
            if (!brokersDoc.RootElement.TryGetProperty("brokers", out var array)
                || array.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (var element in array.EnumerateArray())
            {
                var clientId = element.TryGetProperty("clientId", out var cid) ? cid.GetString() : null;
                var adapter = element.TryGetProperty("adapter", out var ad) ? ad.GetString() : "fubon-neo";
                if (string.IsNullOrWhiteSpace(clientId))
                {
                    continue;
                }

                doc.Profiles.Add(new BrokerProfileEntry
                {
                    ProfileId = Guid.NewGuid().ToString("N"),
                    DisplayName = clientId,
                    AdapterKind = BrokerAdapterKinds.FromBrokerAdapter(adapter ?? "fubon-neo"),
                    ClientId = clientId,
                    Enabled = true,
                });
            }

            if (doc.Profiles.Count > 0)
            {
                SaveProfilesLocked(doc);
            }
        }
    }

    public object ReadFubonEditorPayload(string profileId)
    {
        lock (_gate)
        {
            var entry = RequireProfileLocked(profileId);
            if (!string.Equals(entry.AdapterKind, BrokerAdapterKinds.FubonNeo, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Fubon settings apply only to Fubon Neo profiles.");
            }

            var broker = RequireBrokerElementLocked(entry.ClientId);
            var fubon = broker.TryGetProperty("fubonAccount", out var fa) && fa.ValueKind == JsonValueKind.Object
                ? fa
                : default;
            var connectionRef = broker.TryGetProperty("connectionRef", out var cref) ? cref.GetString() : null;
            var settings = new DesktopSettingsService(_layout);
            var secretsMeta = string.IsNullOrWhiteSpace(connectionRef)
                ? new JsonObject()
                : settings.ReadSecretsMetadata(connectionRef, _secrets);
            return new
            {
                profileId = entry.ProfileId,
                displayName = entry.DisplayName,
                clientId = entry.ClientId,
                connectionRef,
                fubonAccount = fubon.ValueKind == JsonValueKind.Object
                    ? JsonSerializer.Deserialize<object>(fubon.GetRawText(), JsonOptions)
                    : new { loginMode = "password" },
                secrets = JsonSerializer.Deserialize<object>(secretsMeta.ToJsonString(), JsonOptions),
            };
        }
    }

    public object ReadPaperEditorPayload(string profileId)
    {
        lock (_gate)
        {
            var entry = RequireProfileLocked(profileId);
            if (!string.Equals(entry.AdapterKind, BrokerAdapterKinds.PaperTrader, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Paper settings apply only to Paper Trader profiles.");
            }

            return new
            {
                profileId = entry.ProfileId,
                displayName = entry.DisplayName,
                clientId = entry.ClientId,
                paperInitialBalance = entry.PaperInitialBalance ?? "1000000",
            };
        }
    }

    public void SaveFubonEditor(
        string profileId,
        string? displayName,
        JsonElement brokerPatch,
        JsonElement? secretsPatch)
    {
        lock (_gate)
        {
            var doc = LoadProfilesLocked();
            var entry = RequireProfileInDocLocked(doc, profileId);
            if (!string.Equals(entry.AdapterKind, BrokerAdapterKinds.FubonNeo, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Fubon settings apply only to Fubon Neo profiles.");
            }

            if (!string.IsNullOrWhiteSpace(displayName))
            {
                entry.DisplayName = displayName.Trim();
                SaveProfilesLocked(doc);
            }

            MergeBrokerJsonLocked(entry.ClientId, brokerPatch);
            if (secretsPatch is { } secrets)
            {
                var connectionRef = RequireConnectionRefLocked(entry.ClientId);
                WriteSecrets(connectionRef, secrets);
            }
        }
    }

    public void SavePaperEditor(string profileId, string? displayName, string? paperInitialBalance)
    {
        lock (_gate)
        {
            var doc = LoadProfilesLocked();
            var entry = RequireProfileInDocLocked(doc, profileId);
            if (!string.Equals(entry.AdapterKind, BrokerAdapterKinds.PaperTrader, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Paper settings apply only to Paper Trader profiles.");
            }

            if (!string.IsNullOrWhiteSpace(displayName))
            {
                entry.DisplayName = displayName.Trim();
            }

            if (!string.IsNullOrWhiteSpace(paperInitialBalance))
            {
                entry.PaperInitialBalance = paperInitialBalance.Trim();
            }

            SaveProfilesLocked(doc);
        }
    }

    public IReadOnlyList<object> RegisteredAdapterTypes() =>
    [
        new { adapterKind = BrokerAdapterKinds.FubonNeo, label = "富邦 (Fubon Neo)" },
        new { adapterKind = BrokerAdapterKinds.PaperTrader, label = "Paper Trader (模擬交易)" },
    ];

    private void WriteSecrets(string connectionRef, JsonElement secrets)
    {
        var settings = new DesktopSettingsService(_layout);
        settings.WriteSecrets(connectionRef, secrets, _secrets);
    }

    private void EnsureProfilesFile()
    {
        Directory.CreateDirectory(_layout.RootDirectory);
        if (!File.Exists(_layout.BrokerProfilesPath))
        {
            File.WriteAllText(
                _layout.BrokerProfilesPath,
                JsonSerializer.Serialize(new BrokerProfileDocument(), JsonOptions));
        }

        SyncProfilesFromBrokersIfEmpty();
    }

    private BrokerProfileEntry RequireProfileLocked(string profileId)
    {
        var doc = LoadProfilesLocked();
        return RequireProfileInDocLocked(doc, profileId);
    }

    private static BrokerProfileEntry RequireProfileInDocLocked(BrokerProfileDocument doc, string profileId)
    {
        var entry = doc.Profiles.FirstOrDefault(p => string.Equals(p.ProfileId, profileId, StringComparison.Ordinal));
        if (entry is null)
        {
            throw new KeyNotFoundException($"Broker profile '{profileId}' was not found.");
        }

        return entry;
    }

    private BrokerProfileDocument LoadProfilesLocked()
    {
        var json = File.ReadAllText(_layout.BrokerProfilesPath);
        return JsonSerializer.Deserialize<BrokerProfileDocument>(json, JsonOptions) ?? new BrokerProfileDocument();
    }

    private void SaveProfilesLocked(BrokerProfileDocument doc)
    {
        File.WriteAllText(_layout.BrokerProfilesPath, JsonSerializer.Serialize(doc, JsonOptions));
    }

    private string CreateUniqueClientIdLocked(string adapterKind)
    {
        var brokers = LoadBrokersNodeLocked();
        var prefix = adapterKind == BrokerAdapterKinds.PaperTrader ? "paper" : "fubon";
        for (var i = 1; i < 10_000; i++)
        {
            var candidate = $"{prefix}-{i}";
            if (!JsonArrayContainsClientId(brokers, candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Unable to allocate a unique broker clientId.");
    }

    private void AppendBrokerAndAccountLocked(BrokerProfileEntry entry)
    {
        var brokers = LoadBrokersNodeLocked();
        var accounts = LoadAccountsNodeLocked();
        var adapter = BrokerAdapterKinds.ToBrokerAdapter(entry.AdapterKind);
        var broker = new JsonObject
        {
            ["clientId"] = entry.ClientId,
            ["adapter"] = adapter,
            ["venue"] = entry.AdapterKind == BrokerAdapterKinds.PaperTrader ? "SIM" : "TAIFEX",
            ["supportsMarginQuery"] = true,
            ["supportsSequenceGapDetection"] = entry.AdapterKind == BrokerAdapterKinds.FubonNeo,
            ["filledHistoryMaxDays"] = 7,
            ["reportedOrderRatePerSecond"] = 100,
            ["reportedAccountQueryRatePerSecond"] = 100,
        };

        if (entry.AdapterKind == BrokerAdapterKinds.FubonNeo)
        {
            var connectionRef = $"local-{entry.ClientId}";
            broker["connectionRef"] = connectionRef;
            broker["fubonAccount"] = new JsonObject
            {
                ["loginMode"] = "password",
                ["branchNo"] = "",
                ["accountNumber"] = "",
                ["accountName"] = entry.DisplayName,
                ["accountType"] = "F",
            };
        }

        brokers.Add(broker);
        var accountId = entry.AdapterKind == BrokerAdapterKinds.PaperTrader
            ? $"{entry.ClientId}-acct"
            : $"{entry.ClientId}-main";
        accounts.Add(new JsonObject
        {
            ["accountId"] = accountId,
            ["displayName"] = entry.DisplayName,
            ["executionClientId"] = entry.ClientId,
            ["dataClientId"] = entry.ClientId,
            ["liveTradingEnabled"] = true,
            ["allowedAssetClasses"] = new JsonArray("Future"),
        });
        PersistBrokersAndAccountsLocked(brokers, accounts);
    }

    private void RemoveBrokerAndAccountsLocked(string clientId)
    {
        var brokers = LoadBrokersNodeLocked();
        RemoveJsonNodes(
            brokers,
            b => string.Equals(b?["clientId"]?.GetValue<string>(), clientId, StringComparison.OrdinalIgnoreCase));
        if (brokers.Count == 0)
        {
            throw new InvalidOperationException("Cannot remove the last broker from brokers.json.");
        }

        var accounts = LoadAccountsNodeLocked();
        RemoveJsonNodes(
            accounts,
            a => string.Equals(a?["executionClientId"]?.GetValue<string>(), clientId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(a?["dataClientId"]?.GetValue<string>(), clientId, StringComparison.OrdinalIgnoreCase));
        if (accounts.Count == 0)
        {
            throw new InvalidOperationException("Cannot remove the last account from accounts.json.");
        }

        PersistBrokersAndAccountsLocked(brokers, accounts);
    }

    private void MergeBrokerJsonLocked(string clientId, JsonElement patch)
    {
        var brokers = LoadBrokersNodeLocked();
        JsonObject? existing = null;
        for (var i = 0; i < brokers.Count; i++)
        {
            if (!string.Equals(brokers[i]?["clientId"]?.GetValue<string>(), clientId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            existing = JsonNode.Parse(brokers[i]!.ToJsonString())!.AsObject();
            foreach (var prop in patch.EnumerateObject())
            {
                if (string.Equals(prop.Name, "clientId", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var merged = MergeBrokerPatchProperty(prop.Name, prop.Value);
                if (merged is null)
                {
                    continue;
                }

                existing[prop.Name] = merged;
            }

            brokers[i] = JsonNode.Parse(existing.ToJsonString());
            PersistBrokersAndAccountsLocked(brokers, LoadAccountsNodeLocked());
            return;
        }

        throw new InvalidOperationException($"Broker clientId '{clientId}' was not found.");
    }

    private static bool JsonArrayContainsClientId(JsonArray array, string clientId)
    {
        for (var i = 0; i < array.Count; i++)
        {
            if (string.Equals(array[i]?["clientId"]?.GetValue<string>(), clientId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static void RemoveJsonNodes(JsonArray array, Func<JsonNode?, bool> predicate)
    {
        for (var i = array.Count - 1; i >= 0; i--)
        {
            if (predicate(array[i]))
            {
                array.RemoveAt(i);
            }
        }
    }

    private static void PruneUnconfiguredBrokers(JsonArray brokers) =>
        RemoveJsonNodes(brokers, b => !IsConfiguredBroker(b));

    private static void PruneUnconfiguredAccounts(JsonArray accounts) =>
        RemoveJsonNodes(accounts, a => !IsConfiguredAccount(a));

    private static bool IsConfiguredBroker(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return false;
        }

        var clientId = obj["clientId"]?.GetValue<string>();
        var adapter = obj["adapter"]?.GetValue<string>();
        return !string.IsNullOrWhiteSpace(clientId) && !string.IsNullOrWhiteSpace(adapter);
    }

    private static bool IsConfiguredAccount(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return false;
        }

        var accountId = obj["accountId"]?.GetValue<string>();
        var executionClientId = obj["executionClientId"]?.GetValue<string>();
        return !string.IsNullOrWhiteSpace(accountId) && !string.IsNullOrWhiteSpace(executionClientId);
    }

    private JsonElement RequireBrokerElementLocked(string clientId)
    {
        if (!File.Exists(_layout.BrokersPath))
        {
            throw new FileNotFoundException("brokers.json was not found.", _layout.BrokersPath);
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(_layout.BrokersPath));
        foreach (var element in doc.RootElement.GetProperty("brokers").EnumerateArray())
        {
            if (!element.TryGetProperty("clientId", out var cid)
                || !string.Equals(cid.GetString(), clientId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return element.Clone();
        }

        throw new InvalidOperationException($"Broker clientId '{clientId}' was not found.");
    }

    private static JsonNode? MergeBrokerPatchProperty(string name, JsonElement value)
    {
        if (IsForbiddenBrokerSecretKey(name))
        {
            return null;
        }

        if (string.Equals(name, "fubonAccount", StringComparison.OrdinalIgnoreCase)
            && value.ValueKind == JsonValueKind.Object)
        {
            var fubon = new JsonObject();
            foreach (var prop in value.EnumerateObject())
            {
                if (IsForbiddenBrokerSecretKey(prop.Name))
                {
                    continue;
                }

                fubon[prop.Name] = JsonNode.Parse(prop.Value.GetRawText());
            }

            return fubon;
        }

        return JsonNode.Parse(value.GetRawText());
    }

    private static bool IsForbiddenBrokerSecretKey(string name) =>
        string.Equals(name, "password", StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, "apiKey", StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, "certPassword", StringComparison.OrdinalIgnoreCase);

    private string RequireConnectionRefLocked(string clientId)
    {
        var element = RequireBrokerElementLocked(clientId);
        if (!element.TryGetProperty("connectionRef", out var cref)
            || cref.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(cref.GetString()))
        {
            throw new InvalidOperationException($"Broker '{clientId}' requires connectionRef for secrets.");
        }

        return cref.GetString()!;
    }

    private JsonArray LoadBrokersNodeLocked()
    {
        if (!File.Exists(_layout.BrokersPath))
        {
            return new JsonArray();
        }

        var root = JsonNode.Parse(File.ReadAllText(_layout.BrokersPath)) as JsonObject
            ?? throw new InvalidDataException("brokers.json must be a JSON object.");
        return root["brokers"] as JsonArray ?? new JsonArray();
    }

    private JsonArray LoadAccountsNodeLocked()
    {
        if (!File.Exists(_layout.AccountsPath))
        {
            return new JsonArray();
        }

        var root = JsonNode.Parse(File.ReadAllText(_layout.AccountsPath)) as JsonObject
            ?? throw new InvalidDataException("accounts.json must be a JSON object.");
        return root["accounts"] as JsonArray ?? new JsonArray();
    }

    private void PersistBrokersAndAccountsLocked(JsonArray brokers, JsonArray accounts)
    {
        Directory.CreateDirectory(_layout.RootDirectory);
        var brokersClone = JsonNode.Parse(brokers.ToJsonString())!.AsArray();
        var accountsClone = JsonNode.Parse(accounts.ToJsonString())!.AsArray();
        PruneUnconfiguredBrokers(brokersClone);
        PruneUnconfiguredAccounts(accountsClone);
        if (brokersClone.Count == 0)
        {
            throw new InvalidOperationException("brokers.json must declare at least one configured broker.");
        }

        if (accountsClone.Count == 0)
        {
            throw new InvalidOperationException("accounts.json must declare at least one configured account.");
        }
        File.WriteAllText(
            _layout.BrokersPath,
            new JsonObject { ["brokers"] = brokersClone }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(
            _layout.AccountsPath,
            new JsonObject { ["accounts"] = accountsClone }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        BrokerConfigDocuments.LoadRequired(_layout.BrokersPath, _layout.AccountsPath);
    }

    private static BrokerProfileStatusDto ToStatus(BrokerProfileEntry entry, BrokerProfileRuntimeState? runtime)
    {
        var state = !entry.Enabled
            ? BrokerProfileConnectionState.Disabled
            : runtime?.State ?? BrokerProfileConnectionState.Disconnected;
        return new BrokerProfileStatusDto
        {
            ProfileId = entry.ProfileId,
            DisplayName = entry.DisplayName,
            AdapterKind = entry.AdapterKind,
            ClientId = entry.ClientId,
            Enabled = entry.Enabled,
            ConnectionState = MapStateLabel(state),
            LastError = runtime?.LastError,
            PaperInitialBalance = entry.PaperInitialBalance,
        };
    }

    private void SetRuntimeStateLocked(string profileId, BrokerProfileConnectionState state, string? error)
    {
        var entry = RequireProfileLocked(profileId);
        _runtime[profileId] = new BrokerProfileRuntimeState(entry.ClientId, state, error);
    }

    private void ClearRuntimeStateLocked(string profileId, BrokerProfileConnectionState state)
    {
        var entry = RequireProfileLocked(profileId);
        if (state == BrokerProfileConnectionState.Disconnected)
        {
            _runtime.Remove(profileId);
            return;
        }

        _runtime[profileId] = new BrokerProfileRuntimeState(entry.ClientId, state, null);
    }

    private static string MapStateLabel(BrokerProfileConnectionState state) => state switch
    {
        BrokerProfileConnectionState.Connecting => "連線中",
        BrokerProfileConnectionState.Connected => "已連線",
        BrokerProfileConnectionState.Disabled => "已停用",
        BrokerProfileConnectionState.Error => "錯誤",
        _ => "已斷線",
    };

    private sealed record BrokerProfileRuntimeState(
        string ClientId,
        BrokerProfileConnectionState State,
        string? LastError);
}