using QuantTrading.Adapters.Fubon;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonNeoLoginPlannerTests
{
    [Fact]
    public void REQ011_AC02_PlanApiKeyLogin_MatchesSdk250ParameterOrder()
    {
        var options = new FubonNeoConnectionOptions
        {
            LoginMode = FubonNeoLoginMode.ApiKey,
            UserId = "A123456789",
            ApiKey = "api-key-value",
            CertPath = "/certs/user.p12",
            CertPassword = "cert-pass",
            BranchNo = "001",
            AccountNumber = "1",
            AccountName = "n",
            AccountType = "F",
        };

        var plan = FubonNeoLoginPlanner.Plan(options);

        Assert.Equal(FubonNeoLoginMode.ApiKey, plan.Mode);
        Assert.Equal("A123456789", plan.PersonalId);
        Assert.Equal("api-key-value", plan.Second);
        Assert.Equal("/certs/user.p12", plan.CertPath);
        Assert.Equal("cert-pass", plan.CertPass);
    }

    [Fact]
    public void REQ011_PlanPasswordLogin_MapsSdkLoginParameters()
    {
        var options = new FubonNeoConnectionOptions
        {
            LoginMode = FubonNeoLoginMode.Password,
            UserId = "A123456789",
            Password = "login-pass",
            CertPath = "/certs/user.p12",
            CertPassword = "cert-pass",
            BranchNo = "001",
            AccountNumber = "1",
            AccountName = "n",
            AccountType = "F",
        };

        var plan = FubonNeoLoginPlanner.Plan(options);

        Assert.Equal(FubonNeoLoginMode.Password, plan.Mode);
        Assert.Equal("login-pass", plan.Second);
        Assert.Equal("cert-pass", plan.CertPass);
    }
}