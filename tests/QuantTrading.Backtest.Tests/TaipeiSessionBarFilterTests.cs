namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Domain;

public sealed class TaipeiSessionBarFilterTests
{
    private static readonly TimeZoneInfo Taipei = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");

    [Theory]
    [InlineData(8, 44, "regular", false)]
    [InlineData(8, 45, "regular", true)]
    [InlineData(13, 44, "regular", true)]
    [InlineData(13, 45, "regular", true)]
    [InlineData(13, 46, "regular", false)]
    [InlineData(14, 59, "afterhours", false)]
    [InlineData(15, 0, "afterhours", true)]
    [InlineData(5, 0, "afterhours", true)]
    [InlineData(5, 1, "afterhours", false)]
    public void REQ_SymbolSettings_AC20_TaipeiSessionBarFilter_CloseMinute_Included(
        int hour,
        int minute,
        string session,
        bool expectedKept)
    {
        var bar = BarAtTaipei(2026, 6, 2, hour, minute);
        var filtered = TaipeiSessionBarFilter.Filter([bar], session);
        Assert.Equal(expectedKept, filtered.Count == 1);
    }

    private static Bar BarAtTaipei(int y, int m, int d, int hour, int minute)
    {
        var local = new DateTimeOffset(y, m, d, hour, minute, 0, Taipei.GetUtcOffset(new DateTime(y, m, d, hour, minute, 0)));
        var startNs = local.ToUniversalTime().ToUnixTimeMilliseconds() * 1_000_000L;
        return new Bar
        {
            InstrumentId = new InstrumentId("TXFA6"),
            BarType = new BarType("1m"),
            StartTimestamp = new UtcNanoseconds(startNs),
            EndTimestamp = new UtcNanoseconds(startNs + 60_000_000_000L),
            Open = new Price(100m),
            High = new Price(101m),
            Low = new Price(99m),
            Close = new Price(100.5m),
            Volume = new Quantity(1m),
            IsClosed = true,
            Source = "test",
        };
    }
}