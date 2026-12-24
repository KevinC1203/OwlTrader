using QuantTrading.Adapters.Fubon;
using QuantTrading.Application;

namespace QuantTrading.Charts.Tests;

public sealed class DesktopFubonCredentialAssemblerTests
{
    [Fact]
    public void REQ011_BuildForConnectionRef_UsesLoginModeFromBrokersJson()
    {
        var root = Path.Combine(Path.GetTempPath(), $"owl-brokers-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var brokersPath = Path.Combine(root, "brokers.json");
        var accountsPath = Path.Combine(root, "accounts.json");
        try
        {
            File.WriteAllText(
                brokersPath,
                """
                {
                  "brokers": [
                    {
                      "clientId": "fubon-neo-futopt",
                      "adapter": "fubon-neo",
                      "connectionRef": "local-fubon",
                      "fubonAccount": {
                        "loginMode": "apiKey",
                        "branchNo": "001",
                        "accountNumber": "123",
                        "accountName": "Test",
                        "accountType": "F"
                      }
                    }
                  ]
                }
                """);
            File.WriteAllText(accountsPath, """{"accounts":[]}""");

            var options = DesktopFubonCredentialAssembler.BuildForConnectionRef(
                brokersPath,
                "local-fubon",
                (_, field) => field switch
                {
                    "UserId" => "A123456789",
                    "ApiKey" => "key",
                    "CertPath" => "/tmp/x.p12",
                    "CertPassword" => "cp",
                    _ => null,
                });

            Assert.Equal(FubonNeoLoginMode.ApiKey, FubonNeoLoginModeResolver.Resolve(options));
            Assert.Equal("key", options.ApiKey);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void REQ011_BuildForConnectionRef_MapsCertificateAliasToPasswordLogin()
    {
        var root = Path.Combine(Path.GetTempPath(), $"owl-brokers-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var brokersPath = Path.Combine(root, "brokers.json");
        var accountsPath = Path.Combine(root, "accounts.json");
        try
        {
            File.WriteAllText(
                brokersPath,
                """
                {
                  "brokers": [
                    {
                      "clientId": "fubon-neo-futopt",
                      "adapter": "fubon-neo",
                      "connectionRef": "local-fubon",
                      "fubonAccount": {
                        "loginMode": "certificate",
                        "branchNo": "001",
                        "accountNumber": "123",
                        "accountName": "Test",
                        "accountType": "F"
                      }
                    }
                  ]
                }
                """);
            File.WriteAllText(accountsPath, """{"accounts":[]}""");

            var options = DesktopFubonCredentialAssembler.BuildForConnectionRef(
                brokersPath,
                "local-fubon",
                (_, field) => field switch
                {
                    "UserId" => "A123456789",
                    "Password" => "pw",
                    "CertPath" => "/tmp/x.p12",
                    "CertPassword" => "cp",
                    _ => null,
                });

            Assert.Equal(FubonNeoLoginMode.Password, FubonNeoLoginModeResolver.Resolve(options));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}