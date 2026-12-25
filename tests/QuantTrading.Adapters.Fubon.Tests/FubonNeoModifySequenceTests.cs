namespace QuantTrading.Adapters.Fubon.Tests;

using QuantTrading.Adapters.Fubon;

public sealed class FubonNeoModifySequenceTests
{
    [Fact]
    public void REQ013_price_modify_failure_short_circuits_before_quantity()
    {
        var quantityCalls = 0;
        var ok = FubonNeoModifySequence.TryRunPriceThenQuantity(
            wantsPrice: true,
            modifyPrice: () => new TestResponse(false),
            wantsQuantity: true,
            modifyQuantity: () =>
            {
                quantityCalls++;
                return new TestResponse(true);
            },
            static response => response.Ok,
            out _,
            out var message);

        Assert.False(ok);
        Assert.Equal(0, quantityCalls);
        Assert.Contains("Price", message, StringComparison.OrdinalIgnoreCase);
    }

    private sealed record TestResponse(bool Ok);
}