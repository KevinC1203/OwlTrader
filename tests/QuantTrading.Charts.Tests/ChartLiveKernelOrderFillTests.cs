namespace QuantTrading.Charts.Tests;

using QuantTrading.Domain;
using QuantTrading.Strategy.Live;

public sealed class ChartLiveKernelOrderFillTests
{
    [Fact]
    public void REQ_ChartLiveFill_MissingKernelOrder_ReturnsUnconfirmedNotFullQty()
    {
        var result = ChartLiveKernelOrderFill.Resolve(order: null, new Quantity(3m));
        Assert.False(result.Accepted);
        Assert.Equal(0m, result.FilledExecutionQuantity);
        Assert.True(result.IsWarning);
        Assert.Equal("ORDER_NOT_FOUND", result.ErrorCode);
    }
}