using QuantTrading.DataValidation;
using QuantTrading.Domain;

namespace QuantTrading.DataValidation.Tests;

public sealed class BarDataValidationGateTests
{
    private static Bar MakeBar(long endNs, decimal close = 100m) => new()
    {
        InstrumentId = new InstrumentId("TX202612"),
        BarType = new BarType("1m"),
        Open = new Price(close),
        High = new Price(close),
        Low = new Price(close),
        Close = new Price(close),
        Volume = new Quantity(1),
        StartTimestamp = new UtcNanoseconds(endNs - 60_000_000_000L),
        EndTimestamp = new UtcNanoseconds(endNs),
        IsClosed = true,
        Source = "test",
    };

    [Fact]
    public void ADR010_DuplicateBarEndIsError()
    {
        var gate = new BarDataValidationGate();
        var bars = new List<Bar> { MakeBar(100), MakeBar(100) };

        var report = gate.ValidateBars(bars);

        Assert.True(report.HasErrors);
        Assert.Contains(report.Issues, i => i.Code == "BAR_DUPLICATE_END");
    }

    [Fact]
    public void ADR010_ZeroPriceIsError()
    {
        var gate = new BarDataValidationGate();
        var report = gate.ValidateBars([MakeBar(100, 0m)]);

        Assert.True(report.HasErrors);
        Assert.Contains(report.Issues, i => i.Code == "BAR_INVALID_PRICE");
    }
}