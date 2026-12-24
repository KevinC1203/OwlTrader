using QuantTrading.Adapters.Fubon;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonNeoResponseGuardTests
{
    [Fact]
    public void REQ011_AC06_EnsureSuccess_ThrowsWithBrokerMessageWhenNotSuccessful()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            FubonNeoResponseGuard.EnsureSuccess(false, "此 API KEY 未授權該功能", "QuerySinglePosition"));

        Assert.Contains("QuerySinglePosition", ex.Message, StringComparison.Ordinal);
        Assert.Contains("未授權", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void REQ011_EnsureSuccess_AllowsSuccess()
    {
        FubonNeoResponseGuard.EnsureSuccess(true, null, "QuerySinglePosition");
    }
}