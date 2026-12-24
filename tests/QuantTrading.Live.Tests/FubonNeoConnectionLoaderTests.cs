namespace QuantTrading.Live.Tests;

using QuantTrading.Adapters.Fubon;
using QuantTrading.Domain;
using QuantTrading.Live;

public sealed class FubonNeoConnectionLoaderTests
{
    [Fact]
    public void LoadRequired_reads_prefixed_environment_variables()
    {
        const string prefix = "FUBON_NEO_FUBON_NEO_FUTOPT";
        try
        {
            Environment.SetEnvironmentVariable($"{prefix}_BRANCH_NO", "001");
            Environment.SetEnvironmentVariable($"{prefix}_ACCOUNT_NUMBER", "1234567");
            Environment.SetEnvironmentVariable($"{prefix}_ACCOUNT_NAME", "Test");
            Environment.SetEnvironmentVariable($"{prefix}_ACCOUNT_TYPE", "F");
            Environment.SetEnvironmentVariable($"{prefix}_LOGIN_MODE", "apiKey");
            Environment.SetEnvironmentVariable($"{prefix}_USER_ID", "A123456789");
            Environment.SetEnvironmentVariable($"{prefix}_API_KEY", "key");
            Environment.SetEnvironmentVariable($"{prefix}_CERT_PATH", "/tmp/test.p12");
            Environment.SetEnvironmentVariable($"{prefix}_CERT_PASSWORD", "cert");

            var options = FubonNeoConnectionLoader.LoadRequired(new BrokerClientId("fubon-neo-futopt"));

            Assert.Equal("001", options.BranchNo);
            Assert.Equal("1234567", options.AccountNumber);
            Assert.Equal("key", options.ApiKey);
            Assert.Equal("A123456789", options.UserId);
            Assert.Equal("/tmp/test.p12", options.CertPath);
            Assert.Equal(FubonNeoLoginMode.ApiKey, options.LoginMode);
        }
        finally
        {
            Environment.SetEnvironmentVariable($"{prefix}_BRANCH_NO", null);
            Environment.SetEnvironmentVariable($"{prefix}_ACCOUNT_NUMBER", null);
            Environment.SetEnvironmentVariable($"{prefix}_ACCOUNT_NAME", null);
            Environment.SetEnvironmentVariable($"{prefix}_ACCOUNT_TYPE", null);
            Environment.SetEnvironmentVariable($"{prefix}_LOGIN_MODE", null);
            Environment.SetEnvironmentVariable($"{prefix}_USER_ID", null);
            Environment.SetEnvironmentVariable($"{prefix}_API_KEY", null);
            Environment.SetEnvironmentVariable($"{prefix}_CERT_PATH", null);
            Environment.SetEnvironmentVariable($"{prefix}_CERT_PASSWORD", null);
        }
    }
}