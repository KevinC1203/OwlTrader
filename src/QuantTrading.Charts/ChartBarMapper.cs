namespace QuantTrading.Charts;

using QuantTrading.Backtest.BarHistorical;
using QuantTrading.DataEngine;
using QuantTrading.Domain;

public static class ChartBarMapper
{
    public static ChartBarDto ToDto(Bar bar) =>
        new(
            TimeUtcSeconds: NanosecondsToUtcSeconds(bar.StartTimestamp.Value),
            Open: bar.Open.Value,
            High: bar.High.Value,
            Low: bar.Low.Value,
            Close: bar.Close.Value,
            Volume: bar.Volume.Value);

    public static long NanosecondsToUtcSeconds(long utcNanoseconds) =>
        utcNanoseconds / 1_000_000_000L;

    public static UtcNanoseconds UtcSecondsToNanoseconds(long utcSeconds) =>
        new(utcSeconds * 1_000_000_000L);

    public static bool TryParseInterval(string interval, out string normalized) =>
        ChartBarInterval.TryParse(interval, out normalized, out _);

    public static BarType IntervalToBarType(string interval)
    {
        if (!ChartBarInterval.TryParse(interval, out var normalized, out _))
        {
            throw new NotSupportedException($"Interval '{interval}' is not supported.");
        }

        if (ChartBarInterval.IsWeekly(normalized))
        {
            return new BarType("1w");
        }

        return ChartBarInterval.ToStorageBarType(normalized);
    }
}

public sealed record ChartBarDto(
    long TimeUtcSeconds,
    decimal Open,
    decimal High,
    decimal Low,
    decimal Close,
    decimal Volume);