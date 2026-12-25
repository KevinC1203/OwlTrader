using System.Runtime.CompilerServices;
using FubonNeo.Sdk;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonNeoFillCodecTests
{
    private static readonly string InstrumentsPath = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "config", "instruments.taifex.json"));

    [Fact]
    public void REQ002_M4_ParsesFilledTime_NotClockFallback()
    {
        var data = (FutOptFilledData)RuntimeHelpers.GetUninitializedObject(typeof(FutOptFilledData));
        data.date = "2026/12/10";
        data.filledTime = "09:01:02";
        data.symbol = "FITX";
        data.expiryDate = "202612";
        data.filledLot = 1;
        data.filledPrice = 100;
        data.buySell = BsAction.Buy;
        data.branchNo = "1";
        data.account = "2";
        data.orderNo = "3";
        data.filledNo = "4";

        var specs = TaifexInstrumentSpecificationSource.LoadFromFile(InstrumentsPath);
        var fill = FubonNeoFillCodec.ToDomainFill(
            data,
            new AccountId("a"),
            () => new UtcNanoseconds(999),
            specs);

        Assert.NotEqual(999, fill.EventTimestamp.Value);
        Assert.Equal("TX-202612", fill.InstrumentId.Value);
    }
}