using QuantTrading.Adapters.Fubon;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonNeoLotMathTests
{
    [Fact]
    public void REQ002_M1_RemainingUsesAfterLotMinusFilled()
    {
        Assert.Equal(8, FubonNeoLotMath.EffectiveAfterLot(10, 8));
        Assert.Equal(5, FubonNeoLotMath.RemainingLots(10, 8, 3));
    }

    [Fact]
    public void REQ002_M1_FallsBackToLotWhenAfterLotUnset()
    {
        Assert.Equal(6, FubonNeoLotMath.EffectiveAfterLot(6, 0));
        Assert.Equal(4, FubonNeoLotMath.RemainingLots(6, 0, 2));
    }
}