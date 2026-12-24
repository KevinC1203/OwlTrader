using QuantTrading.Adapters.Fubon;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonNeoLoginModeResolverTests
{
    [Theory]
    [InlineData("password", FubonNeoLoginMode.Password)]
    [InlineData("certificate", FubonNeoLoginMode.Password)]
    [InlineData("apiKey", FubonNeoLoginMode.ApiKey)]
    [InlineData("API_KEY", FubonNeoLoginMode.ApiKey)]
    public void REQ011_ParseLoginMode_AcceptsDesktopAndEnvTokens(string raw, FubonNeoLoginMode expected) =>
        Assert.Equal(expected, FubonNeoLoginModeResolver.Parse(raw));

    [Fact]
    public void REQ011_Resolve_UsesExplicitLoginModeOverStoredCredentials()
    {
        var options = new FubonNeoConnectionOptions
        {
            LoginMode = FubonNeoLoginMode.Password,
            ApiKey = "key",
            BranchNo = "1",
            AccountNumber = "1",
            AccountName = "n",
            AccountType = "F",
        };

        Assert.Equal(FubonNeoLoginMode.Password, FubonNeoLoginModeResolver.Resolve(options));
    }

    [Fact]
    public void REQ011_Resolve_InfersApiKeyWhenOnlyApiCredentialsPresent()
    {
        var options = new FubonNeoConnectionOptions
        {
            ApiKey = "key",
            BranchNo = "1",
            AccountNumber = "1",
            AccountName = "n",
            AccountType = "F",
        };

        Assert.Equal(FubonNeoLoginMode.ApiKey, FubonNeoLoginModeResolver.Resolve(options));
    }
}