using System.Runtime.CompilerServices;
using FubonNeo.Sdk;
using QuantTrading.Adapters.Fubon;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonNeoLotMathTests
{
    [Fact]
    public void REQ002_M1_RemainingUsesAfterLotMinusFilled()
    {
        var row = Empty<FutOptOrderResult>();
        row.lot = 10;
        row.afterLot = 8;
        row.filledLot = 3;

        Assert.Equal(8, FubonNeoLotMath.EffectiveAfterLot(row));
        Assert.Equal(5, FubonNeoLotMath.RemainingLots(row));
    }

    [Fact]
    public void REQ002_M1_FallsBackToLotWhenAfterLotUnset()
    {
        var row = Empty<FutOptOrderResult>();
        row.lot = 6;
        row.afterLot = 0;
        row.filledLot = 2;

        Assert.Equal(6, FubonNeoLotMath.EffectiveAfterLot(row));
        Assert.Equal(4, FubonNeoLotMath.RemainingLots(row));
    }

    private static T Empty<T>() where T : class =>
        (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
}