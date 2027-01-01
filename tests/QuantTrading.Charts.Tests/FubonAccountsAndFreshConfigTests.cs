using System.Text.Json;
using System.Text.Json.Nodes;
using FubonNeo.Sdk;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Application;
using QuantTrading.BrokerRouting;
using QuantTrading.Charts.Settings;
using QuantTrading.Domain;

namespace QuantTrading.Charts.Tests;

public sealed class FubonAccountsAndFreshConfigTests
{
    [Fact]
    public void REQ011_FubonNeoAccountsSynchronizer_RegistersStockAndFutOptAccountsAndWritesAccountsJson()
    {
        using var env = new FreshDesktopEnv();
        var profiles = new BrokerProfileService(env.Layout, env.Secrets);
        var fubon = profiles.AddProfile(BrokerAdapterKinds.FubonNeo, "富邦主帳");
        var paper = profiles.AddProfile(BrokerAdapterKinds.PaperTrader, "Paper Trader");

        // Pre-seed a stale fubon account to ensure synchronizer replaces stale entries while keeping paper.
        var existingRoot = JsonNode.Parse(File.ReadAllText(env.Layout.AccountsPath))!.AsObject();
        existingRoot["accounts"]!.AsArray().Add(new JsonObject
        {
            ["accountId"] = $"{fubon.ClientId}-stale",
            ["displayName"] = "Stale",
            ["executionClientId"] = fubon.ClientId,
            ["dataClientId"] = fubon.ClientId,
            ["liveTradingEnabled"] = true,
        });
        File.WriteAllText(env.Layout.AccountsPath, existingRoot.ToJsonString());

        var discovered = new List<Account>
        {
            new("王小明", "9809", "1112223", "stock"),
            new("王小明", "F002000", "4445556", "F"),
        };

        var summaries = FubonNeoAccountsSynchronizer.SyncDiscoveredAccounts(
            env.Layout.BrokersPath,
            env.Layout.AccountsPath,
            new BrokerClientId(fubon.ClientId),
            fubon.DisplayName,
            discovered);

        Assert.Equal(2, summaries.Count);

        var loaded = BrokerConfigDocuments.LoadRequired(env.Layout.BrokersPath, env.Layout.AccountsPath);
        Assert.DoesNotContain(loaded.Accounts, a => a.AccountId.Value == $"{fubon.ClientId}-stale");
        Assert.Contains(loaded.Accounts, a => a.ExecutionClientId.Value == paper.ClientId);

        var stockBinding = Assert.Single(
            loaded.Accounts,
            a => a.ExecutionClientId.Value == fubon.ClientId && a.FubonAccountType == "stock");
        Assert.Equal("9809", stockBinding.FubonBranchNo);
        Assert.Equal("1112223", stockBinding.FubonAccountNumber);
        Assert.Contains(AssetClass.Stock, stockBinding.AllowedAssetClasses);
        Assert.Equal("富邦主帳 · 9809-1112223 (證券)", stockBinding.DisplayName);

        var futBinding = Assert.Single(
            loaded.Accounts,
            a => a.ExecutionClientId.Value == fubon.ClientId && a.FubonAccountType == "futopt");
        Assert.Equal("F002000", futBinding.FubonBranchNo);
        Assert.Equal("4445556", futBinding.FubonAccountNumber);
        Assert.Contains(AssetClass.Future, futBinding.AllowedAssetClasses);
        Assert.Equal("富邦主帳 · F002000-4445556 (期貨)", futBinding.DisplayName);
    }

    [Fact]
    public void REQ000_ValidateRuntimeFile_AllowsNullAndMissingOptionalNumbers_RejectsNonPositive()
    {
        using var env = new FreshDesktopEnv();

        // Template runtime.json has null for marketDataMaxStalenessSeconds and coreQueueLatencyWarnMs.
        DesktopSettingsValidation.ValidateRuntimeFile(env.Layout.RuntimePath);

        // Missing optional properties also succeed.
        File.WriteAllText(env.Layout.RuntimePath, """{ "barTimestampConvention": "open" }""");
        DesktopSettingsValidation.ValidateRuntimeFile(env.Layout.RuntimePath);

        // Positive number succeeds.
        File.WriteAllText(
            env.Layout.RuntimePath,
            """{ "barTimestampConvention": "open", "marketDataMaxStalenessSeconds": 30, "coreQueueLatencyWarnMs": 50 }""");
        DesktopSettingsValidation.ValidateRuntimeFile(env.Layout.RuntimePath);

        // Zero or negative or wrong type fails.
        File.WriteAllText(
            env.Layout.RuntimePath,
            """{ "barTimestampConvention": "open", "marketDataMaxStalenessSeconds": 0 }""");
        Assert.Throws<InvalidDataException>(() => DesktopSettingsValidation.ValidateRuntimeFile(env.Layout.RuntimePath));

        File.WriteAllText(
            env.Layout.RuntimePath,
            """{ "barTimestampConvention": "open", "marketDataMaxStalenessSeconds": "bad" }""");
        Assert.Throws<InvalidDataException>(() => DesktopSettingsValidation.ValidateRuntimeFile(env.Layout.RuntimePath));
    }

    [Fact]
    public void REQ000_CollectLiveStartupErrors_FreshTemplateConfig_SucceedsForBrokerConnect()
    {
        using var env = new FreshDesktopEnv();
        var profiles = new BrokerProfileService(env.Layout, env.Secrets);
        _ = profiles.AddProfile(BrokerAdapterKinds.FubonNeo, "富邦 (Fubon Neo)");

        var errors = DesktopSettingsValidation.CollectLiveStartupErrors(
            env.Layout.BrokersPath,
            env.Layout.AccountsPath,
            env.Settings.ResolveInstrumentsPath(),
            env.Layout.RiskLimitsPath,
            env.Layout.RuntimePath,
            env.Layout.CatalogPath,
            env.Layout.ReconciliationPath,
            requireVerifiedForLive: false);

        Assert.Empty(errors);
    }

    [Fact]
    public async Task REQ000_MultiBrokerLiveBootstrap_FreshTemplateConfigWithFubonProfile_ReachesRuntimeWithoutBlockingLogin()
    {
        using var env = new FreshDesktopEnv();
        var profiles = new BrokerProfileService(env.Layout, env.Secrets);
        var fubon = profiles.AddProfile(BrokerAdapterKinds.FubonNeo, "富邦 (Fubon Neo)");
        SeedFubonSecrets(env.Secrets, $"local-{fubon.ClientId}", "A123456789");

        var connections = DesktopFubonCredentialAssembler.BuildFromLocalConfig(
            env.Layout.BrokersPath,
            env.Layout.AccountsPath,
            env.Secrets.Get);
        Assert.NotNull(connections);
        Assert.True(connections.ContainsKey(new BrokerClientId(fubon.ClientId)));

        var dbPath = Path.Combine(env.Root, "journal", "fresh-bootstrap.db");
        var paths = new QuantTrading.Live.MultiBrokerLivePaths
        {
            BrokersJsonPath = env.Layout.BrokersPath,
            AccountsJsonPath = env.Layout.AccountsPath,
            EventJournalDbPath = dbPath,
            TradingPaths = new QuantTrading.Live.LiveTradingConfigPaths
            {
                InstrumentsConfigPath = env.Settings.ResolveInstrumentsPath(),
                RiskLimitsPath = env.Layout.RiskLimitsPath,
                HolidayCalendarPath = env.Layout.HolidayCalendarPath,
            },
        };

        var components = QuantTrading.Live.MultiBrokerLiveBootstrap.Create(
            paths,
            new TestNoOpStrategy(),
            _ => { },
            _ => { },
            connections,
            marginCheckEnabled: true);
        await using var runtime = components.Runtime;

        Assert.True(components.Registry.TryGetExecution(new BrokerClientId(fubon.ClientId), out var exec));
        Assert.IsType<FubonNeoExecutionClient>(exec);
    }

    [Fact]
    public async Task REQ011_LegacyTestConnection_UsesFubonProfileOwningConnectionRef_NotFirstProfile()
    {
        using var env = new FreshDesktopEnv();
        var profiles = new BrokerProfileService(env.Layout, env.Secrets);
        var first = profiles.AddProfile(BrokerAdapterKinds.FubonNeo, "富邦一號");
        var second = profiles.AddProfile(BrokerAdapterKinds.FubonNeo, "富邦二號");

        SeedFubonSecrets(env.Secrets, $"local-{first.ClientId}", "FIRST_ID");
        SeedFubonSecrets(env.Secrets, $"local-{second.ClientId}", "SECOND_ID");

        var runtime = new DesktopRuntimeService(
            new TradingApplicationService(),
            env.Settings,
            env.Secrets,
            env.RepoRoot,
            brokerProfiles: profiles);

        BrokerClientId? capturedClientId = null;
        string? capturedDisplayName = null;
        string? capturedUserId = null;
        runtime.TestFubonConnectionOverride = (_, _, clientId, displayName, options, _) =>
        {
            capturedClientId = clientId;
            capturedDisplayName = displayName;
            capturedUserId = options.UserId;
            IReadOnlyList<FubonNeoDiscoveredAccountSummary> result =
            [
                new("Bob", "F002000", "2222222", "futopt", "Bob · F002000-2222222 (futopt)"),
            ];
            return Task.FromResult(result);
        };

        _ = await runtime.TestConnectionAsync($"local-{second.ClientId}", CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(new BrokerClientId(second.ClientId), capturedClientId);
        Assert.Equal("富邦二號", capturedDisplayName);
        Assert.Equal("SECOND_ID", capturedUserId);
    }

    [Fact]
    public async Task REQ011_LegacyTestConnection_UnownedOrUnknownConnectionRef_ThrowsWithoutHardcodedFallback()
    {
        using var env = new FreshDesktopEnv();
        var profiles = new BrokerProfileService(env.Layout, env.Secrets);
        var fubon = profiles.AddProfile(BrokerAdapterKinds.FubonNeo, "富邦一號");
        SeedFubonSecrets(env.Secrets, $"local-{fubon.ClientId}", "FIRST_ID");

        var runtimeWithProfiles = new DesktopRuntimeService(
            new TradingApplicationService(),
            env.Settings,
            env.Secrets,
            env.RepoRoot,
            brokerProfiles: profiles);
        var called = false;
        runtimeWithProfiles.TestFubonConnectionOverride = (_, _, _, _, _, _) =>
        {
            called = true;
            return Task.FromResult<IReadOnlyList<FubonNeoDiscoveredAccountSummary>>([]);
        };

        // Unknown connectionRef must fail cleanly.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runtimeWithProfiles.TestConnectionAsync("local-does-not-exist", CancellationToken.None))
            .ConfigureAwait(true);

        // Broker present in brokers.json with no owning Fubon profile must fail (no "fubon" fallback).
        var brokersNode = JsonNode.Parse(File.ReadAllText(env.Layout.BrokersPath))!.AsObject();
        brokersNode["brokers"]!.AsArray().Add(new JsonObject
        {
            ["clientId"] = "orphan-fubon",
            ["adapter"] = "fubon-neo",
            ["venue"] = "TAIFEX",
            ["supportsMarginQuery"] = true,
            ["supportsSequenceGapDetection"] = true,
            ["filledHistoryMaxDays"] = 7,
            ["reportedOrderRatePerSecond"] = 100,
            ["reportedAccountQueryRatePerSecond"] = 100,
            ["connectionRef"] = "local-orphan-fubon",
            ["fubonAccount"] = new JsonObject { ["loginMode"] = "password" },
        });
        File.WriteAllText(env.Layout.BrokersPath, brokersNode.ToJsonString());
        SeedFubonSecrets(env.Secrets, "local-orphan-fubon", "ORPHAN_ID");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runtimeWithProfiles.TestConnectionAsync("local-orphan-fubon", CancellationToken.None))
            .ConfigureAwait(true);

        // Runtime without BrokerProfileService must also fail (no "fubon" fallback).
        var runtimeWithoutProfiles = new DesktopRuntimeService(
            new TradingApplicationService(),
            env.Settings,
            env.Secrets,
            env.RepoRoot,
            brokerProfiles: null);
        runtimeWithoutProfiles.TestFubonConnectionOverride = (_, _, _, _, _, _) =>
        {
            called = true;
            return Task.FromResult<IReadOnlyList<FubonNeoDiscoveredAccountSummary>>([]);
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runtimeWithoutProfiles.TestConnectionAsync($"local-{fubon.ClientId}", CancellationToken.None))
            .ConfigureAwait(true);

        Assert.False(called);
    }

    [Fact]
    public void REQ011_ListAccounts_FormatsFubonLabelsWithProfileBranchAccountAndTypeWithoutRepeatingAccountId()
    {
        using var env = new FreshDesktopEnv();
        var profiles = new BrokerProfileService(env.Layout, env.Secrets);
        var fubon = profiles.AddProfile(BrokerAdapterKinds.FubonNeo, "富邦 (Fubon Neo)");
        _ = profiles.AddProfile(BrokerAdapterKinds.PaperTrader, "Paper Trader");

        _ = FubonNeoAccountsSynchronizer.SyncDiscoveredAccounts(
            env.Layout.BrokersPath,
            env.Layout.AccountsPath,
            new BrokerClientId(fubon.ClientId),
            fubon.DisplayName,
            [
                new("Alice", "9809", "1234567", "stock"),
                new("Alice", "F002000", "7654321", "futopt"),
            ]);

        var runtime = new DesktopRuntimeService(
            new TradingApplicationService(),
            env.Settings,
            env.Secrets,
            env.RepoRoot,
            brokerProfiles: profiles);

        var accountsJson = JsonSerializer.Serialize(runtime.ListAccounts());
        using var doc = JsonDocument.Parse(accountsJson);
        var items = doc.RootElement.EnumerateArray().ToList();

        var stock = Assert.Single(items, i => i.GetProperty("fubonAccountType").GetString() == "stock");
        Assert.Equal("富邦 (Fubon Neo) · 9809-1234567 (證券)", stock.GetProperty("displayName").GetString());
        Assert.DoesNotContain(
            stock.GetProperty("accountId").GetString()!,
            stock.GetProperty("displayName").GetString()!,
            StringComparison.Ordinal);

        var fut = Assert.Single(items, i => i.GetProperty("fubonAccountType").GetString() == "futopt");
        Assert.Equal("富邦 (Fubon Neo) · F002000-7654321 (期貨)", fut.GetProperty("displayName").GetString());
        Assert.DoesNotContain(
            fut.GetProperty("accountId").GetString()!,
            fut.GetProperty("displayName").GetString()!,
            StringComparison.Ordinal);

        var paper = Assert.Single(items, i => i.GetProperty("brokerProfileName").GetString() == "Paper Trader");
        Assert.Equal("Paper Trader", paper.GetProperty("displayName").GetString());
    }

    private static void SeedFubonSecrets(MemoryDesktopSecretStore secrets, string connectionRef, string userId)
    {
        secrets.Set(connectionRef, "UserId", userId);
        secrets.Set(connectionRef, "Password", "test-password");
        secrets.Set(connectionRef, "CertPath", "/tmp/fake-cert.pfx");
        secrets.Set(connectionRef, "CertPassword", "test-cert-password");
    }

    private sealed class FreshDesktopEnv : IDisposable
    {
        public FreshDesktopEnv()
        {
            RepoRoot = RepoLayout.FindRepositoryRoot();
            Root = Path.Combine(Path.GetTempPath(), $"owl-fresh-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Root);
            Layout = new DesktopConfigLayout(Root, RepoRoot);
            Settings = new DesktopSettingsService(Layout);
            Secrets = new MemoryDesktopSecretStore();
        }

        public string RepoRoot { get; }

        public string Root { get; }

        public DesktopConfigLayout Layout { get; }

        public DesktopSettingsService Settings { get; }

        public MemoryDesktopSecretStore Secrets { get; }

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }

    private sealed class TestNoOpStrategy : QuantTrading.Abstractions.IStrategy
    {
        public string StrategyId => "test-noop";

        public void OnStart(QuantTrading.Abstractions.IStrategyContext context)
        {
        }

        public void OnQuote(QuoteTick quote)
        {
        }

        public void OnTrade(TradeTick trade)
        {
        }

        public void OnBar(Bar bar)
        {
        }

        public void OnOrderEvent(OrderEvent orderEvent)
        {
        }

        public void OnStop()
        {
        }
    }
}
