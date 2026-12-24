using QuantTrading.Adapters.Fubon;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonNeoLoginPlannerTests
{
    [Fact]
    public void REQ011_AC02_PlanApiKeyLogin_MatchesSdk250ParameterOrder()
    {
        var options = new FubonNeoConnectionOptions
        {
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

        Assert.True(plan.UseApiKey);
        Assert.Equal("A123456789", plan.PersonalId);
        Assert.Equal("api-key-value", plan.Second);
        Assert.Equal("/certs/user.p12", plan.CertPath);
        Assert.Equal("cert-pass", plan.CertPass);
    }

    [Fact]
    public void REQ011_PlanApiKeyLogin_DefaultsCertPassToPersonalId()
    {
        var options = new FubonNeoConnectionOptions
        {
            UserId = "A123456789",
            ApiKey = "api-key-value",
            CertPath = "/certs/user.p12",
            BranchNo = "001",
            AccountNumber = "1",
            AccountName = "n",
            AccountType = "F",
        };

        var plan = FubonNeoLoginPlanner.Plan(options);

        Assert.Equal("A123456789", plan.CertPass);
    }
}