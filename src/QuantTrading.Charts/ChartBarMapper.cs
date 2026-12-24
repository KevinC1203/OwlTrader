namespace QuantTrading.Charts;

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

    public static BarType IntervalToBarType(string interval) =>
        interval.Trim().ToLowerInvariant() switch
        {
            "1m" or "5m" or "15m" or "30m" or "60m" or "1h" => BarAggregation.OneMinute,
            "1d" => BarAggregation.OneDay,
            _ => throw new NotSupportedException($"Interval '{interval}' is not supported yet."),
        };
}

public sealed record ChartBarDto(
    long TimeUtcSeconds,
    decimal Open,
    decimal High,
    decimal Low,
    decimal Close,
    decimal Volume);