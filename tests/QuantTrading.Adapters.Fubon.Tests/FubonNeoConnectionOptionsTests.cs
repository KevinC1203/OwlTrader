using QuantTrading.Adapters.Fubon;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonNeoConnectionOptionsTests
{
    [Fact]
    public void REQ011_AC01_PasswordLogin_RequiresAllFourFields()
    {
        var options = new FubonNeoConnectionOptions
        {
            LoginMode = FubonNeoLoginMode.Password,
            UserId = "A123456789",
            Password = "pw",
            CertPath = "/tmp/test.p12",
            CertPassword = "cert",
            BranchNo = "001",
            AccountNumber = "1234567",
            AccountName = "Test",
            AccountType = "F",
        };

        options.ValidateOrThrow();
    }

    [Fact]
    public void REQ011_AC01_ApiKeyLogin_RequiresAllFourFieldsWithoutPassword()
    {
        var options = new FubonNeoConnectionOptions
        {
            LoginMode = FubonNeoLoginMode.ApiKey,
            UserId = "A123456789",
            ApiKey = "api-key",
            CertPath = "/tmp/test.p12",
            CertPassword = "cert",
            BranchNo = "001",
            AccountNumber = "1234567",
            AccountName = "Test",
            AccountType = "F",
        };

        options.ValidateOrThrow();
    }

    [Fact]
    public void REQ011_PasswordLogin_RejectsMissingPassword()
    {
        var options = new FubonNeoConnectionOptions
        {
            LoginMode = FubonNeoLoginMode.Password,
            UserId = "A123456789",
            CertPath = "/tmp/test.p12",
            CertPassword = "cert",
            BranchNo = "001",
            AccountNumber = "1234567",
            AccountName = "Test",
            AccountType = "F",
        };

        var ex = Assert.Throws<InvalidOperationException>(() => options.ValidateOrThrow());
        Assert.Contains("Password", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void REQ011_ApiKeyLogin_RejectsMissingApiKey()
    {
        var options = new FubonNeoConnectionOptions
        {
            LoginMode = FubonNeoLoginMode.ApiKey,
            UserId = "A123456789",
            CertPath = "/tmp/test.p12",
            CertPassword = "cert",
            BranchNo = "001",
            AccountNumber = "1234567",
            AccountName = "Test",
            AccountType = "F",
        };

        var ex = Assert.Throws<InvalidOperationException>(() => options.ValidateOrThrow());
        Assert.Contains("ApiKey", ex.Message, StringComparison.Ordinal);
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
}