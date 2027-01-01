namespace QuantTrading.Charts.Settings;

using System.Globalization;
using System.Text.Json;
using QuantTrading.Abstractions;
using QuantTrading.Abstractions.RuntimeLogging;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Application;
using QuantTrading.BrokerRouting;
using QuantTrading.DataCatalog;
using QuantTrading.Domain;

public sealed class DesktopRuntimeService
{
    private readonly TradingApplicationService _trading;
    private readonly DesktopSettingsService _settings;
    private readonly IDesktopSecretStore _secrets;
    private readonly string _repoRoot;
    private readonly IRuntimeLogSink? _logs;
    private readonly BrokerProfileService? _brokerProfiles;
    private readonly SymbolMappingStore? _symbolMappings;
    private readonly object _gate = new();
    private string? _selectedAccountId;
    private string _statusText = "Idle";
    private bool _busy;
    private object? _lastBacktest;
    private object? _lastImport;

    public TradingApplicationService Trading => _trading;

    internal Func<string, string, BrokerClientId, string, FubonNeoConnectionOptions, CancellationToken, Task<IReadOnlyList<FubonNeoDiscoveredAccountSummary>>>? TestFubonConnectionOverride { get; set; }

    public DesktopRuntimeService(
        TradingApplicationService trading,
        DesktopSettingsService settings,
        IDesktopSecretStore secrets,
        string repoRoot,
        IRuntimeLogSink? logs = null,
        BrokerProfileService? brokerProfiles = null,
        SymbolMappingStore? symbolMappings = null)
    {
        _trading = trading ?? throw new ArgumentNullException(nameof(trading));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        _repoRoot = repoRoot;
        _logs = logs;
        _brokerProfiles = brokerProfiles;
        _symbolMappings = symbolMappings;
    }

    public BrokerProfileService BrokerProfiles => _brokerProfiles
        ?? throw new InvalidOperationException("Broker profiles are only available in the desktop host.");

    public SymbolMappingStore SymbolMappings => _symbolMappings
        ?? throw new InvalidOperationException("Symbol mappings are only available in the desktop host.");

    public object GetStatus()
    {
        lock (_gate)
        {
            return new
            {
                runtimeActive = _trading.IsRuntimeActive,
                selectedAccountId = _selectedAccountId,
                statusText = _statusText,
                busy = _busy,
                lastBacktest = _lastBacktest,
                lastImport = _lastImport,
            };
        }
    }

    public IReadOnlyList<object> ListAccounts()
    {
        try
        {
            var loaded = BrokerConfigDocuments.LoadRequired(
                _settings.Layout.BrokersPath,
                _settings.Layout.AccountsPath);
            var profileByClient = _brokerProfiles?.ListStatuses()
                .ToDictionary(p => p.ClientId, p => p, StringComparer.OrdinalIgnoreCase)
                ?? new Dictionary<string, BrokerProfileStatusDto>(StringComparer.OrdinalIgnoreCase);
            IReadOnlyList<TradingAccountBinding> accounts = _trading.IsRuntimeActive
                ? _trading.GetTradingAccounts()
                : loaded.Accounts;
            return accounts
                .Select(a =>
                {
                    var clientId = a.ExecutionClientId.Value;
                    profileByClient.TryGetValue(clientId, out var profile);
                    var connected = _brokerProfiles?.IsClientConnected(clientId) == true;
                    var label = FormatAccountLabel(a, profile);
                    return (object)new
                    {
                        accountId = a.AccountId.Value,
                        displayName = label,
                        brokerProfileId = profile?.ProfileId,
                        brokerProfileName = profile?.DisplayName,
                        brokerClientId = clientId,
                        brokerConnected = connected,
                        fubonBranchNo = a.FubonBranchNo,
                        fubonAccountNumber = a.FubonAccountNumber,
                        fubonAccountType = a.FubonAccountType,
                    };
                })
                .ToList();
        }
        catch (Exception ex) when (ex is InvalidOperationException or FileNotFoundException or JsonException)
        {
            return [];
        }
    }

    public void SetSelectedAccount(string? accountId)
    {
        lock (_gate)
        {
            _selectedAccountId = string.IsNullOrWhiteSpace(accountId) ? null : accountId;
        }
    }

    public string? SelectedAccountId
    {
        get
        {
            lock (_gate)
            {
                return _selectedAccountId;
            }
        }
    }

    public async Task StartDemoAsync(CancellationToken cancellationToken)
    {
        await RunExclusiveAsync(
            "Starting multi-account demo...",
            async () =>
            {
                _trading.RuntimeLogs = _logs;
                await _trading.StartMultiBrokerDemoAsync(cancellationToken).ConfigureAwait(false);
                SelectFirstAccount();
                SetStatus("Multi-account demo running");
                _logs.LogSystem(RuntimeLogLevel.Info, "Runtime", "Multi-account demo runtime started.");
            }).ConfigureAwait(false);
    }

    public async Task StartLiveAsync(bool useSamplePaths, CancellationToken cancellationToken)
    {
        await RunExclusiveAsync(
            "Starting live...",
            async () =>
            {
                if (useSamplePaths)
                {
                    _trading.RuntimeLogs = _logs;
                    await _trading.StartFubonNeoLiveAsync(cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    var errors = DesktopSettingsValidation.CollectLiveStartupErrors(
                        _settings.Layout.BrokersPath,
                        _settings.Layout.AccountsPath,
                        _settings.ResolveInstrumentsPath(),
                        _settings.Layout.RiskLimitsPath,
                        _settings.Layout.RuntimePath,
                        _settings.Layout.CatalogPath,
                        _settings.Layout.ReconciliationPath);
                    if (errors.Count > 0)
                    {
                        throw new InvalidOperationException(
                            "Live startup blocked: " + string.Join(" ", errors));
                    }

                    var paths = BuildLocalLivePaths();
                    _trading.RuntimeLogs = _logs;
                    await _trading.StartLocalLiveAsync(paths, _secrets.Get, cancellationToken).ConfigureAwait(false);
                }

                SelectFirstAccount();
                SetStatus("Live runtime running");
                _logs.LogSystem(RuntimeLogLevel.Info, "Runtime", "Live trading runtime started.");
            }).ConfigureAwait(false);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await RunExclusiveAsync(
            "Stopping runtime...",
            async () =>
            {
                await _trading.StopAsync(cancellationToken).ConfigureAwait(false);
                SetStatus("Runtime stopped");
                _logs.LogSystem(RuntimeLogLevel.Info, "Runtime", "Trading runtime stopped.");
            }).ConfigureAwait(false);
    }

    public FubonNeoConnectionOptions BuildQuoteConnection(string connectionRef)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionRef);
        return DesktopFubonCredentialAssembler.BuildForConnectionRef(
            _settings.Layout.BrokersPath,
            connectionRef,
            _secrets.Get);
    }

    public async Task ConnectBrokerProfileAsync(string profileId, CancellationToken cancellationToken)
    {
        var profiles = BrokerProfiles;
        var entry = profiles.GetProfile(profileId);
        if (!entry.Enabled)
        {
            throw new InvalidOperationException("Disabled broker profiles cannot connect.");
        }

        profiles.MarkConnecting(profileId);
        try
        {
            if (!_trading.IsRuntimeActive)
            {
                var errors = DesktopSettingsValidation.CollectLiveStartupErrors(
                    _settings.Layout.BrokersPath,
                    _settings.Layout.AccountsPath,
                    _settings.ResolveInstrumentsPath(),
                    _settings.Layout.RiskLimitsPath,
                    _settings.Layout.RuntimePath,
                    _settings.Layout.CatalogPath,
                    _settings.Layout.ReconciliationPath,
                    requireVerifiedForLive: false);
                if (errors.Count > 0)
                {
                    throw new InvalidOperationException("Live startup blocked: " + string.Join(" ", errors));
                }

                var paths = BuildLocalLivePaths();
                _trading.RuntimeLogs = _logs;
                await _trading.StartLocalLiveAsync(paths, _secrets.Get, connectAllBrokers: false, cancellationToken)
                    .ConfigureAwait(false);
                SelectFirstAccount();
            }

            await _trading.ConnectBrokerClientAsync(new BrokerClientId(entry.ClientId), cancellationToken)
                .ConfigureAwait(false);
            var activeAccounts = _trading.GetTradingAccounts();
            if (SelectedAccountId is null
                || !activeAccounts.Any(a => string.Equals(a.AccountId.Value, SelectedAccountId, StringComparison.Ordinal)))
            {
                SelectFirstAccount();
            }

            profiles.MarkConnected(profileId);
            SetStatus($"Broker '{entry.DisplayName}' connected");
        }
        catch (Exception ex)
        {
            profiles.MarkError(profileId, ex.Message);
            throw;
        }
    }

    public async Task DisconnectBrokerProfileAsync(string profileId, CancellationToken cancellationToken)
    {
        var profiles = BrokerProfiles;
        var entry = profiles.GetProfile(profileId);
        if (_trading.IsRuntimeActive)
        {
            await _trading.DisconnectBrokerClientAsync(new BrokerClientId(entry.ClientId), cancellationToken)
                .ConfigureAwait(false);
        }

        profiles.MarkDisconnected(profileId);
        SetStatus($"Broker '{entry.DisplayName}' disconnected");
    }

    public async Task EnableBrokerProfileAsync(string profileId, bool enabled, CancellationToken cancellationToken)
    {
        if (!enabled)
        {
            var state = BrokerProfiles.GetConnectionState(profileId);
            if (state is BrokerProfileConnectionState.Connected or BrokerProfileConnectionState.Connecting)
            {
                await DisconnectBrokerProfileAsync(profileId, cancellationToken).ConfigureAwait(false);
            }
        }

        BrokerProfiles.SetEnabled(profileId, enabled);
    }

    public async Task<object> TestConnectionAsync(string connectionRef, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionRef);
        var entry = ResolveFubonProfileForConnectionRef(connectionRef);
        var options = DesktopFubonCredentialAssembler.BuildForConnectionRef(
            _settings.Layout.BrokersPath,
            connectionRef,
            _secrets.Get);

        var testConnection = TestFubonConnectionOverride ?? _trading.TestFubonConnectionAsync;
        var summaries = await testConnection(
            _settings.Layout.BrokersPath,
            _settings.Layout.AccountsPath,
            new BrokerClientId(entry.ClientId),
            entry.DisplayName,
            options,
            cancellationToken).ConfigureAwait(false);
        SetStatus($"Connection '{connectionRef}' succeeded");
        _logs?.LogApi(RuntimeLogLevel.Info, "Broker", $"Connection test succeeded ({connectionRef}). Discovered {summaries.Count} accounts.");
        return new { ok = true, accounts = summaries };
    }

    internal BrokerProfileEntry ResolveFubonProfileForConnectionRef(string connectionRef)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionRef);
        if (_brokerProfiles is null)
        {
            throw new InvalidOperationException(
                $"No Fubon broker profile owns connectionRef '{connectionRef}'.");
        }

        var brokerClientId = FindBrokerClientIdByConnectionRef(_settings.Layout.BrokersPath, connectionRef);
        if (string.IsNullOrWhiteSpace(brokerClientId))
        {
            throw new InvalidOperationException(
                $"No Fubon broker profile owns connectionRef '{connectionRef}'.");
        }

        var status = _brokerProfiles.ListStatuses().FirstOrDefault(p =>
            string.Equals(p.ClientId, brokerClientId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(p.AdapterKind, BrokerAdapterKinds.FubonNeo, StringComparison.OrdinalIgnoreCase));
        if (status is null)
        {
            throw new InvalidOperationException(
                $"No Fubon broker profile owns connectionRef '{connectionRef}'.");
        }

        return _brokerProfiles.GetProfile(status.ProfileId);
    }

    internal static string FormatAccountLabel(TradingAccountBinding account, BrokerProfileStatusDto? profile)
    {
        var profileName = profile?.DisplayName?.Trim();
        if (FubonNeoAccountKey.TryFromBinding(account) is { } fubonKey)
        {
            var typeLabel = fubonKey.AccountType switch
            {
                "stock" => "證券",
                "futopt" => "期貨",
                _ => fubonKey.AccountType,
            };
            var core = $"{fubonKey.BranchNo}-{fubonKey.AccountNumber} ({typeLabel})";
            return string.IsNullOrWhiteSpace(profileName)
                ? core
                : $"{profileName} · {core}";
        }

        if (string.IsNullOrWhiteSpace(profileName))
        {
            return account.DisplayName;
        }

        if (string.Equals(account.DisplayName.Trim(), profileName, StringComparison.OrdinalIgnoreCase))
        {
            return profileName;
        }

        return $"{profileName} · {account.DisplayName}";
    }

    private static string? FindBrokerClientIdByConnectionRef(string brokersJsonPath, string connectionRef)
    {
        if (!File.Exists(brokersJsonPath))
        {
            return null;
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(brokersJsonPath));
        if (!doc.RootElement.TryGetProperty("brokers", out var brokers) || brokers.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var broker in brokers.EnumerateArray())
        {
            var itemRef = broker.TryGetProperty("connectionRef", out var r) && r.ValueKind == JsonValueKind.String
                ? r.GetString()
                : null;
            if (!string.Equals(itemRef, connectionRef, StringComparison.Ordinal))
            {
                continue;
            }

            var clientId = broker.TryGetProperty("clientId", out var c) && c.ValueKind == JsonValueKind.String
                ? c.GetString()
                : null;
            if (!string.IsNullOrWhiteSpace(clientId))
            {
                return clientId;
            }
        }

        return null;
    }

    public async Task<object> TestConnectionAsync(string profileId, string connectionRef, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionRef);
        var entry = BrokerProfiles.GetProfile(profileId);
        var summaries = await _trading.TestLocalFubonConnectionAsync(
            _settings.Layout.BrokersPath,
            _settings.Layout.AccountsPath,
            connectionRef,
            new BrokerClientId(entry.ClientId),
            entry.DisplayName,
            _secrets.Get,
            cancellationToken).ConfigureAwait(false);
        SetStatus($"Connection '{connectionRef}' succeeded");
        _logs.LogApi(RuntimeLogLevel.Info, "Broker", $"Connection test succeeded ({connectionRef}). Discovered {summaries.Count} accounts.");
        return new { ok = true, accounts = summaries };
    }

    public async Task<object> RunBacktestAsync(JsonElement? overrideProfile, CancellationToken cancellationToken)
    {
        object? resultPayload = null;
        await RunExclusiveAsync(
            "Running backtest...",
            async () =>
            {
                var profileJson = overrideProfile is { } element
                    ? element.GetRawText()
                    : _settings.ReadDocument("backtest.profile");
                _settings.WriteDocument("backtest.profile", profileJson);
                var request = ParseBacktestRequest(profileJson);
                var catalog = LoadCatalogOptions();
                var backtest = new BacktestApplicationService(catalog);
                var result = await backtest.RunAsync(request, progress: null, cancellationToken).ConfigureAwait(false);
                resultPayload = new
                {
                    orders = result.Orders.Count,
                    fills = result.Fills.Count,
                    realizedPnL = result.RealizedPnL.Value,
                    totalFees = result.TotalFees.Value,
                    manifest = result.ReproducibilityManifest,
                    warnings = result.Warnings,
                };
                lock (_gate)
                {
                    _lastBacktest = resultPayload;
                }

                SetStatus("Backtest completed");
            }).ConfigureAwait(false);
        return resultPayload ?? new { };
    }

    public object GetBacktestStatus()
    {
        lock (_gate)
        {
            return new { busy = _busy, statusText = _statusText, lastBacktest = _lastBacktest };
        }
    }

    public async Task<object> ImportCatalogAsync(JsonElement body, CancellationToken cancellationToken)
    {
        object? resultPayload = null;
        await RunExclusiveAsync(
            "Importing catalog...",
            async () =>
            {
                var profileId = body.TryGetProperty("profileId", out var profileEl) ? profileEl.GetString() : null;
                var source = body.TryGetProperty("sourceFilePath", out var sourceEl) ? sourceEl.GetString() : null;
                var instrument = body.TryGetProperty("instrumentId", out var instEl) ? instEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(profileId) || string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(instrument))
                {
                    throw new InvalidOperationException("profileId, sourceFilePath, and instrumentId are required.");
                }

                var catalog = LoadCatalogOptions();
                var import = new CatalogImportApplicationService(catalog);
                var request = new CatalogImportRequest
                {
                    ProfileId = profileId,
                    ImportProfilesDirectory = CatalogImportApplicationService.DefaultImportProfilesDirectory(_repoRoot),
                    SourceFilePath = source,
                    InstrumentId = new InstrumentId(instrument),
                };
                var result = await import.ImportAsync(request, progress: null, cancellationToken).ConfigureAwait(false);
                resultPayload = new
                {
                    succeeded = result.Succeeded,
                    acceptedRows = result.AcceptedRows,
                    rejectedRows = result.RejectedRows,
                    parquet = result.OutputParquetPath,
                    manifestVersion = result.DatasetManifestVersion,
                    issues = result.ValidationReport.Issues.Take(10).Select(i => new
                    {
                        i.Code,
                        i.Message,
                        i.SourceLine,
                    }),
                };
                lock (_gate)
                {
                    _lastImport = resultPayload;
                }

                SetStatus(result.Succeeded ? "Import completed" : "Import completed with validation issues");
            }).ConfigureAwait(false);
        return resultPayload ?? new { };
    }

    public IReadOnlyList<object> ListImportProfiles()
    {
        var dir = CatalogImportApplicationService.DefaultImportProfilesDirectory(_repoRoot);
        if (!Directory.Exists(dir))
        {
            return [];
        }

        return Directory.EnumerateFiles(dir, "*.json")
            .Select(path =>
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var id = doc.RootElement.TryGetProperty("profileId", out var p) ? p.GetString() : Path.GetFileNameWithoutExtension(path);
                return (object)new { profileId = id, path };
            })
            .ToList();
    }

    private MultiBrokerApplicationPaths BuildLocalLivePaths()
    {
        Directory.CreateDirectory(_settings.Layout.JournalDirectory);
        return new MultiBrokerApplicationPaths
        {
            BrokersJsonPath = _settings.Layout.BrokersPath,
            AccountsJsonPath = _settings.Layout.AccountsPath,
            InstrumentsConfigPath = _settings.ResolveInstrumentsPath(),
            RiskLimitsPath = _settings.Layout.RiskLimitsPath,
            HolidayCalendarPath = _settings.Layout.HolidayCalendarPath,
            EventJournalDbPath = Path.Combine(_settings.Layout.JournalDirectory, $"owl-live-{Guid.NewGuid():N}.db"),
            LoadFubonNeoCredentialsFromEnvironment = false,
            RequireBrokerReconciliation = true,
            MarginCheckEnabled = true,
        };
    }

    private DataCatalogOptions LoadCatalogOptions()
    {
        DesktopSettingsValidation.ValidateCatalogFile(_settings.Layout.CatalogPath);
        return CatalogImportApplicationService.LoadCatalogOptions(_settings.Layout.CatalogPath, _repoRoot);
    }

    private static BacktestRequest ParseBacktestRequest(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var startDate = RequireString(root, "startDateTaipei");
        var endDate = RequireString(root, "endDateTaipei");
        var start = TaipeiDateToUtcNs(startDate, endOfDayExclusive: false);
        var end = TaipeiDateToUtcNs(endDate, endOfDayExclusive: true);
        if (end.Value <= start.Value)
        {
            throw new InvalidOperationException("Backtest end date must be on or after the start date.");
        }

        var strategyId = RequireString(root, "strategyId");
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty("strategyParameters", out var paramsEl) && paramsEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in paramsEl.EnumerateObject())
            {
                parameters[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                    ? prop.Value.GetString() ?? string.Empty
                    : prop.Value.GetRawText();
            }
        }

        var instruments = ReadStringArray(root, "instruments").Select(s => new InstrumentId(s)).ToList();
        var barTypes = ReadStringArray(root, "barTypes").Select(s => new BarType(s)).ToList();
        if (instruments.Count == 0 || barTypes.Count == 0)
        {
            throw new InvalidOperationException("Backtest requires at least one instrument and bar type.");
        }

        int? seed = null;
        if (root.TryGetProperty("randomSeed", out var seedEl) && seedEl.ValueKind == JsonValueKind.Number
            && seedEl.TryGetInt32(out var seedValue))
        {
            seed = seedValue;
        }

        return new BacktestRequest
        {
            StrategyId = new StrategyId(strategyId),
            StrategyParameters = parameters,
            Instruments = instruments,
            BarTypes = barTypes,
            StartInclusive = start,
            EndExclusive = end,
            InitialCapital = new Money(decimal.Parse(RequireString(root, "initialCapital"), CultureInfo.InvariantCulture)),
            AccountCurrency = RequireString(root, "accountCurrency"),
            FeeModelConfiguration = RequireString(root, "feeModelConfiguration"),
            SlippageModelConfiguration = RequireString(root, "slippageModelConfiguration"),
            FillModelConfiguration = RequireString(root, "fillModelConfiguration"),
            DataManifestVersion = RequireString(root, "dataManifestVersion"),
            RandomSeed = seed,
        };
    }

    private static UtcNanoseconds TaipeiDateToUtcNs(string date, bool endOfDayExclusive)
    {
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            throw new InvalidOperationException($"Date '{date}' must be yyyy-MM-dd in Asia/Taipei.");
        }

        var local = endOfDayExclusive
            ? day.AddDays(1).ToDateTime(TimeOnly.MinValue)
            : day.ToDateTime(TimeOnly.MinValue);
        var tz = ResolveTaipeiTimeZone();
        var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), tz);
        var ns = new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
        return new UtcNanoseconds(ns);
    }

    private static TimeZoneInfo ResolveTaipeiTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Taipei Standard Time");
        }
    }

    private static IReadOnlyList<string> ReadStringArray(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return array.EnumerateArray()
            .Select(e => e.GetString())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Cast<string>()
            .ToList();
    }

    private static string RequireString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(prop.GetString()))
        {
            throw new InvalidOperationException($"Backtest profile requires '{name}'.");
        }

        return prop.GetString()!;
    }

    private void SelectFirstAccount()
    {
        var first = _trading.GetTradingAccounts().FirstOrDefault();
        if (first is not null)
        {
            SetSelectedAccount(first.AccountId.Value);
        }
    }

    private async Task RunExclusiveAsync(string startingStatus, Func<Task> action)
    {
        lock (_gate)
        {
            if (_busy)
            {
                throw new InvalidOperationException("Another desktop runtime operation is already running.");
            }

            _busy = true;
            _statusText = startingStatus;
        }

        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message);
            throw;
        }
        finally
        {
            lock (_gate)
            {
                _busy = false;
            }
        }
    }

    private void SetStatus(string text)
    {
        lock (_gate)
        {
            _statusText = text;
        }
    }
}
