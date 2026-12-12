namespace QuantTrading.DataValidation.Tests;

using QuantTrading.DataValidation;
using QuantTrading.Domain;

public sealed class BarSeriesValidatorTests
{
    [Fact]
    public void ARCHITECTURE_416_detects_duplicate_bar_end_timestamp()
    {
        var bars = new[]
        {
            SampleBar(1, 100),
            SampleBar(1, 101),
        };
        var report = BarSeriesValidator.Validate(bars);
        Assert.True(report.HasErrors);
        Assert.Contains(report.Issues, i => i.Code == "ERR_DUPLICATE_TIMESTAMP");
    }

    private static Bar SampleBar(long endNs, decimal close) =>
        new()
        {
            InstrumentId = new InstrumentId("TX"),
            BarType = new BarType("1m"),
            Open = new Price(close),
            High = new Price(close),
            Low = new Price(close),
            Close = new Price(close),
            Volume = new Quantity(1),
            StartTimestamp = new UtcNanoseconds(endNs - 60_000_000_000),
            EndTimestamp = new UtcNanoseconds(endNs),
            IsClosed = true,
            Source = "test",
        };
}