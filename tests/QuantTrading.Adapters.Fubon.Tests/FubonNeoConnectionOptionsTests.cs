using QuantTrading.Adapters.Fubon;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonNeoConnectionOptionsTests
{
    [Fact]
    public void REQ011_AC01_ApiKeyLogin_AcceptsUserIdApiKeyAndCertWithoutLegacySecrets()
    {
        var options = new FubonNeoConnectionOptions
        {
            UserId = "A123456789",
            ApiKey = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
            CertPath = "/tmp/test.p12",
            BranchNo = "001",
            AccountNumber = "1234567",
            AccountName = "Test",
            AccountType = "F",
        };

        options.ValidateOrThrow();
    }

    [Fact]
    public void REQ011_ApiKeyLogin_RequiresUserId()
    {
        var options = new FubonNeoConnectionOptions
        {
            ApiKey = "key",
            CertPath = "/tmp/test.p12",
            BranchNo = "001",
            AccountNumber = "1234567",
            AccountName = "Test",
            AccountType = "F",
        };

        var ex = Assert.Throws<InvalidOperationException>(() => options.ValidateOrThrow());
        Assert.Contains("UserId", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void REQ011_AC05_NormalizeRealtimeBaseUrl_TreatsWhitespaceAsNull()
    {
        Assert.Null(FubonNeoSession.NormalizeRealtimeWebSocketBaseUrl(null));
        Assert.Null(FubonNeoSession.NormalizeRealtimeWebSocketBaseUrl(""));
        Assert.Null(FubonNeoSession.NormalizeRealtimeWebSocketBaseUrl("   "));
        Assert.Equal(
            "wss://express.fugle.tw/marketdata",
            FubonNeoSession.NormalizeRealtimeWebSocketBaseUrl(" wss://express.fugle.tw/marketdata "));
    }

    [Fact]
    public void REQ011_CertificateLogin_StillRequiresPasswordAndCert()
    {
        var options = new FubonNeoConnectionOptions
        {
            UserId = "A123456789",
            Password = "secret",
            CertPath = "/tmp/test.p12",
            CertPassword = "A123456789",
            BranchNo = "001",
            AccountNumber = "1234567",
            AccountName = "Test",
            AccountType = "F",
        };

        options.ValidateOrThrow();
    }
}