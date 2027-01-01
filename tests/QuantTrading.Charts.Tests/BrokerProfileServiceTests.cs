using System.Text.Json;
using System.Text.Json.Nodes;
using QuantTrading.Application;
using QuantTrading.BrokerRouting;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Charts.Settings;

namespace QuantTrading.Charts.Tests;

public sealed class BrokerProfileServiceTests
{
    [Fact]
    public void REQ011_BrokerProfile_AddFubonAndPaper_CreatesBrokersAndAccountsJson()
    {
        using var env = new TestDesktopConfigEnv();
        var service = new BrokerProfileService(env.Layout, env.Secrets);

        var fubon = service.AddProfile(BrokerAdapterKinds.FubonNeo, "富邦 Neo");
        var paper = service.AddProfile(BrokerAdapterKinds.PaperTrader, "Paper Trader");

        Assert.Equal(BrokerAdapterKinds.FubonNeo, fubon.AdapterKind);
        Assert.Equal(BrokerAdapterKinds.PaperTrader, paper.AdapterKind);
        Assert.NotEqual(fubon.ClientId, paper.ClientId);

        var brokers = JsonNode.Parse(File.ReadAllText(env.Layout.BrokersPath))!.AsObject();
        var accounts = JsonNode.Parse(File.ReadAllText(env.Layout.AccountsPath))!.AsObject();
        Assert.Contains(
            brokers["brokers"]!.AsArray(),
            b => string.Equals(b!["clientId"]!.GetValue<string>(), fubon.ClientId, StringComparison.Ordinal));
        Assert.Contains(
            brokers["brokers"]!.AsArray(),
            b => string.Equals(b!["clientId"]!.GetValue<string>(), paper.ClientId, StringComparison.Ordinal));
    }

    [Fact]
    public void REQ011_BrokerProfile_RenameEnableDisable_DeleteLifecycle()
    {
        using var env = new TestDesktopConfigEnv();
        var service = new BrokerProfileService(env.Layout, env.Secrets);
        var created = service.AddProfile(BrokerAdapterKinds.PaperTrader, "Paper");

        service.RenameProfile(created.ProfileId, "模擬");
        var renamed = service.ListStatuses().Single(p => p.ProfileId == created.ProfileId);
        Assert.Equal("模擬", renamed.DisplayName);

        service.SetEnabled(created.ProfileId, false);
        Assert.Equal(
            "已停用",
            service.ListStatuses().First(p => p.ProfileId == created.ProfileId).ConnectionState);

        service.SetEnabled(created.ProfileId, true);
        var second = service.AddProfile(BrokerAdapterKinds.PaperTrader, "Paper 2");
        service.RemoveProfile(second.ProfileId);
        Assert.DoesNotContain(service.ListStatuses(), p => p.ProfileId == second.ProfileId);
        Assert.Contains(service.ListStatuses(), p => p.ProfileId == created.ProfileId);
    }

    [Fact]
    public void REQ011_BrokerProfile_ConnectionStateTransitions_IndependentProfiles()
    {
        using var env = new TestDesktopConfigEnv();
        var service = new BrokerProfileService(env.Layout, env.Secrets);
        var a = service.AddProfile(BrokerAdapterKinds.PaperTrader, "Paper A");
        var b = service.AddProfile(BrokerAdapterKinds.PaperTrader, "Paper B");

        service.MarkConnected(a.ProfileId);
        service.MarkDisconnected(b.ProfileId);
        var statuses = service.ListStatuses();
        Assert.Equal("已連線", statuses.First(p => p.ProfileId == a.ProfileId).ConnectionState);
        Assert.Equal("已斷線", statuses.First(p => p.ProfileId == b.ProfileId).ConnectionState);
        Assert.True(service.IsClientConnected(a.ClientId));
        Assert.False(service.IsClientConnected(b.ClientId));
    }

    [Fact]
    public void REQ011_FubonEditor_ReadPayload_AfterAddProfile_DoesNotUseDisposedJsonDocument()
    {
        using var env = new TestDesktopConfigEnv();
        var service = new BrokerProfileService(env.Layout, env.Secrets);
        var created = service.AddProfile(BrokerAdapterKinds.FubonNeo, "富邦 Neo");

        var payload = service.ReadFubonEditorPayload(created.ProfileId);
        var json = JsonSerializer.Serialize(payload);

        Assert.Contains("connectionRef", json, StringComparison.Ordinal);
        Assert.Contains("fubonAccount", json, StringComparison.Ordinal);
        Assert.Contains(created.ClientId, json, StringComparison.Ordinal);
    }

    [Fact]
    public void REQ011_FubonEditor_Save_WritesSecretsToStore_NotBrokersJson()
    {
        using var env = new TestDesktopConfigEnv();
        var service = new BrokerProfileService(env.Layout, env.Secrets);
        var created = service.AddProfile(BrokerAdapterKinds.FubonNeo, "富邦 Neo");
        var connectionRef = "local-" + created.ClientId;

        var brokerPatch = JsonSerializer.SerializeToElement(new
        {
            connectionRef,
            fubonAccount = new
            {
                loginMode = "password",
                branchNo = "001",
                accountNumber = "1234567",
                accountName = "Test",
                accountType = "F",
            },
        });
        var secretsPatch = JsonSerializer.SerializeToElement(new
        {
            userId = "A123456789",
            password = "secret-password",
            certPath = "/tmp/cert.p12",
            certPassword = "cert-secret",
        });

        service.SaveFubonEditor(created.ProfileId, "富邦 Neo", brokerPatch, secretsPatch);

        var brokersText = File.ReadAllText(env.Layout.BrokersPath);
        var profilesText = File.ReadAllText(env.Layout.BrokerProfilesPath);
        Assert.DoesNotContain("secret-password", brokersText);
        Assert.DoesNotContain("cert-secret", brokersText);
        Assert.DoesNotContain("A123456789", brokersText);
        Assert.DoesNotContain("secret-password", profilesText);

        Assert.True(env.Secrets.Has(connectionRef, "Password"));
        Assert.Equal("secret-password", env.Secrets.Get(connectionRef, "Password"));
        Assert.Equal("A123456789", env.Secrets.Get(connectionRef, "UserId"));

        _ = service.ReadFubonEditorPayload(created.ProfileId);
    }

    [Fact]
    public void REQ011_MergeBrokerJson_StripsPlaintextSecretKeysFromBrokerPatch()
    {
        using var env = new TestDesktopConfigEnv();
        var service = new BrokerProfileService(env.Layout, env.Secrets);
        var created = service.AddProfile(BrokerAdapterKinds.FubonNeo, "富邦 Neo");

        var brokerPatch = JsonSerializer.SerializeToElement(new
        {
            connectionRef = "local-" + created.ClientId,
            password = "top-level-evil",
            apiKey = "top-api-evil",
            certPassword = "top-cert-evil",
            fubonAccount = new
            {
                loginMode = "apiKey",
                branchNo = "001",
                accountNumber = "1",
                accountName = "N",
                accountType = "F",
                password = "nested-password",
                apiKey = "nested-api",
                certPassword = "nested-cert",
            },
        });

        service.SaveFubonEditor(created.ProfileId, null, brokerPatch, null);
        var brokersText = File.ReadAllText(env.Layout.BrokersPath);
        Assert.DoesNotContain("top-level-evil", brokersText);
        Assert.DoesNotContain("top-api-evil", brokersText);
        Assert.DoesNotContain("top-cert-evil", brokersText);
        Assert.DoesNotContain("nested-password", brokersText);
        Assert.DoesNotContain("nested-api", brokersText);
        Assert.DoesNotContain("nested-cert", brokersText);
    }

    [Fact]
    public void REQ011_AddProfile_FromTemplateBrokersJson_SucceedsForFubonAndPaper()
    {
        using var env = new TemplateDesktopConfigEnv();
        var service = new BrokerProfileService(env.Layout, env.Secrets);

        var fubon = service.AddProfile(BrokerAdapterKinds.FubonNeo, "富邦 Neo");
        var paper = service.AddProfile(BrokerAdapterKinds.PaperTrader, "Paper Trader");

        Assert.Equal(BrokerAdapterKinds.FubonNeo, fubon.AdapterKind);
        Assert.Equal(BrokerAdapterKinds.PaperTrader, paper.AdapterKind);
        BrokerConfigDocuments.LoadRequired(env.Layout.BrokersPath, env.Layout.AccountsPath);
    }

    [Fact]
    public void REQ011_FubonEditor_PasswordVsApiKey_AssemblesCredentialsWithoutPlaintextInBrokersJson()
    {
        using var env = new TestDesktopConfigEnv();
        var service = new BrokerProfileService(env.Layout, env.Secrets);
        var created = service.AddProfile(BrokerAdapterKinds.FubonNeo, "富邦");

        env.Secrets.Set("local-" + created.ClientId, "UserId", "A123456789");
        env.Secrets.Set("local-" + created.ClientId, "Password", "secret-password");
        env.Secrets.Set("local-" + created.ClientId, "CertPath", "/tmp/cert.p12");
        env.Secrets.Set("local-" + created.ClientId, "CertPassword", "cert-secret");

        var passwordBroker = JsonSerializer.SerializeToElement(new
        {
            connectionRef = "local-" + created.ClientId,
            fubonAccount = new
            {
                loginMode = "password",
                branchNo = "001",
                accountNumber = "1234567",
                accountName = "Test",
                accountType = "F",
            },
        });
        service.SaveFubonEditor(created.ProfileId, "富邦", passwordBroker, null);

        var brokersText = File.ReadAllText(env.Layout.BrokersPath);
        Assert.DoesNotContain("secret-password", brokersText);
        Assert.DoesNotContain("cert-secret", brokersText);

        var options = DesktopFubonCredentialAssembler.BuildForConnectionRef(
            env.Layout.BrokersPath,
            "local-" + created.ClientId,
            env.Secrets.Get);
        Assert.Equal(FubonNeoLoginMode.Password, FubonNeoLoginModeResolver.Resolve(options));
        Assert.Equal("secret-password", options.Password);

        env.Secrets.Set("local-" + created.ClientId, "ApiKey", "api-secret");
        var apiBroker = JsonSerializer.SerializeToElement(new
        {
            connectionRef = "local-" + created.ClientId,
            fubonAccount = new
            {
                loginMode = "apiKey",
                branchNo = "001",
                accountNumber = "1234567",
                accountName = "Test",
                accountType = "F",
            },
        });
        service.SaveFubonEditor(created.ProfileId, "富邦", apiBroker, null);
        options = DesktopFubonCredentialAssembler.BuildForConnectionRef(
            env.Layout.BrokersPath,
            "local-" + created.ClientId,
            env.Secrets.Get);
        Assert.Equal(FubonNeoLoginMode.ApiKey, FubonNeoLoginModeResolver.Resolve(options));
        Assert.Equal("api-secret", options.ApiKey);
        Assert.DoesNotContain("api-secret", File.ReadAllText(env.Layout.BrokersPath));
    }

    private sealed class TestDesktopConfigEnv : IDisposable
    {
        public TestDesktopConfigEnv()
        {
            Root = Path.Combine(Path.GetTempPath(), $"owl-profile-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Root);
            Layout = new DesktopConfigLayout(Root, RepoLayout.FindRepositoryRoot());
            Secrets = new MemoryDesktopSecretStore();
            File.WriteAllText(
                Layout.BrokersPath,
                """
                {
                  "brokers": [
                    {
                      "clientId": "placeholder-broker",
                      "adapter": "example",
                      "venue": "SIM",
                      "supportsMarginQuery": true,
                      "supportsSequenceGapDetection": false,
                      "filledHistoryMaxDays": 7,
                      "reportedOrderRatePerSecond": 100,
                      "reportedAccountQueryRatePerSecond": 100
                    }
                  ]
                }
                """);
        }

        public string Root { get; }

        public DesktopConfigLayout Layout { get; }

        public MemoryDesktopSecretStore Secrets { get; }

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }

    private sealed class TemplateDesktopConfigEnv : IDisposable
    {
        public TemplateDesktopConfigEnv()
        {
            var repo = RepoLayout.FindRepositoryRoot();
            Root = Path.Combine(Path.GetTempPath(), $"owl-template-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Root);
            Layout = new DesktopConfigLayout(Root, repo);
            Secrets = new MemoryDesktopSecretStore();
            File.Copy(Path.Combine(repo, "docs", "config", "templates", "brokers.json"), Layout.BrokersPath, overwrite: true);
            File.Copy(Path.Combine(repo, "docs", "config", "templates", "accounts.json"), Layout.AccountsPath, overwrite: true);
            File.WriteAllText(Layout.BrokerProfilesPath, """{"version":1,"profiles":[]}""");
        }

        public string Root { get; }

        public DesktopConfigLayout Layout { get; }

        public MemoryDesktopSecretStore Secrets { get; }

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}