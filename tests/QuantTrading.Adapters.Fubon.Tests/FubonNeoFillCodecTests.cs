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
        var data = new FutOptFilledData(
            date: "2026/12/10",
            branchNo: "1",
            account: "2",
            orderNo: "3",
            seqNo: null,
            symbol: "FITX",
            buySell: BsAction.Buy,
            filledNo: "4",
            filledAvgPrice: 100,
            filledLot: 1,
            filledPrice: 100,
            orderType: FutOptOrderType.Auto,
            filledTime: "09:01:02",
            expiryDate: "202612",
            strikePrice: null,
            callPut: null,
            symbolLeg2: null,
            expiryDateLeg2: null,
            strikePriceLeg2: null,
            callPutLeg2: null,
            buySellLeg2: null,
            userDef: "M1");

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