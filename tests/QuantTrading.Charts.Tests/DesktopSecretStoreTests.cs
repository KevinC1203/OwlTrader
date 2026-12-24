using System.Text.Json;
using QuantTrading.Charts.Settings;

namespace QuantTrading.Charts.Tests;

public sealed class DesktopSecretStoreTests
{
    [Fact]
    public void Secrets_MemoryStore_RoundTripsWithoutExposingValuesInMetadata()
    {
        var store = new MemoryDesktopSecretStore();
        store.Set("fubon-main", "Password", "secret-value");
        store.Set("fubon-main", "CertPath", @"C:\certs\user.pfx");

        Assert.Equal("secret-value", store.Get("fubon-main", "Password"));
        Assert.True(store.Has("fubon-main", "Password"));

        var repoRoot = FindRepoRoot();
        var root = Path.Combine(Path.GetTempPath(), $"owl-secrets-{Guid.NewGuid():N}");
        try
        {
            var settings = new DesktopSettingsService(new DesktopConfigLayout(root, repoRoot));
            var metadata = settings.ReadSecretsMetadata("fubon-main", store);
            var json = metadata.ToJsonString();
            Assert.DoesNotContain("secret-value", json, StringComparison.Ordinal);
            Assert.Contains("hasPassword", json, StringComparison.Ordinal);
            Assert.Equal(@"C:\certs\user.pfx", metadata["certPath"]?.GetValue<string>());
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void Secrets_WriteSecrets_UpdatesStoreFromCamelCasePayload()
    {
        var store = new MemoryDesktopSecretStore();
        var repoRoot = FindRepoRoot();
        var root = Path.Combine(Path.GetTempPath(), $"owl-secrets-{Guid.NewGuid():N}");
        try
        {
            var settings = new DesktopSettingsService(new DesktopConfigLayout(root, repoRoot));
            using var doc = JsonDocument.Parse("""{"password":"p@ss","apiKey":"k"}""");
            settings.WriteSecrets("conn-1", doc.RootElement, store);
            Assert.Equal("p@ss", store.Get("conn-1", "Password"));
            Assert.Equal("k", store.Get("conn-1", "ApiKey"));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "QuantTrading.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root.");
    }
}
