using QuantTrading.Charts;
using QuantTrading.DataEngine;
using QuantTrading.Domain;

namespace QuantTrading.Charts.Tests;

public sealed class ChartBarMapperTests
{
    [Fact]
    public void REQ011_ChartBarMapper_ConvertsStartTimestampToUtcSeconds()
    {
        var startNs = 1_700_000_000_000_000_000L;
        var bar = new Bar
        {
            InstrumentId = new InstrumentId("TX"),
            BarType = BarAggregation.OneMinute,
            Open = new Price(21000m),
            High = new Price(21001m),
            Low = new Price(20999m),
            Close = new Price(21000.5m),
            Volume = new Quantity(12m),
            StartTimestamp = new UtcNanoseconds(startNs),
            EndTimestamp = new UtcNanoseconds(startNs + BarAggregation.NanosecondsPerMinute),
            IsClosed = true,
            Source = "test",
        };

        var dto = ChartBarMapper.ToDto(bar);

        Assert.Equal(1_700_000_000L, dto.TimeUtcSeconds);
        Assert.Equal(21000m, dto.Open);
        Assert.Equal(21000.5m, dto.Close);
        Assert.Equal(12m, dto.Volume);
    }

    [Fact]
    public void REQ012_AC06_IntervalToBarType_MapsOneDay()
    {
        Assert.Equal("1d", ChartBarMapper.IntervalToBarType("1d").Value);
    }

    [Fact]
    public void REQ_Wave1_AC04_IntervalToBarType_SupportsWeeklyWithoutThrow()
    {
        Assert.Equal("1w", ChartBarMapper.IntervalToBarType("1w").Value);
    }

    [Theory]
    [InlineData("5m")]
    [InlineData("15m")]
    [InlineData("1h")]
    public void REQ_Wave1_AC05_TryParseInterval_AcceptsChartIntervals(string interval)
    {
        Assert.True(ChartBarMapper.TryParseInterval(interval, out var normalized));
        Assert.Equal(interval, normalized);
    }
}