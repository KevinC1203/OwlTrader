namespace QuantTrading.Backtest.BarHistorical;

using QuantTrading.DataEngine;
using QuantTrading.Domain;

public static class ChartBarInterval
{
    public static bool TryParse(string interval, out string normalized, out int minutes)
    {
        normalized = interval.Trim().ToLowerInvariant();
        minutes = normalized switch
        {
            "1m" => 1,
            "3m" => 3,
            "5m" => 5,
            "15m" => 15,
            "30m" => 30,
            "60m" or "1h" => 60,
            "2h" => 120,
            "4h" => 240,
            "1d" => 24 * 60,
            "1w" => 0,
            _ => 0,
        };
        return minutes > 0 || IsWeekly(normalized);
    }

    public static bool IsWeekly(string interval) =>
        interval.Trim().ToLowerInvariant() is "1w";

    public static BarType ToStorageBarType(string interval)
    {
        var normalized = interval.Trim().ToLowerInvariant();
        if (IsWeekly(normalized))
        {
            return BarAggregation.OneDay;
        }

        return normalized switch
        {
            "1d" => BarAggregation.OneDay,
            _ => BarAggregation.OneMinute,
        };
    }

    public static bool RequiresResample(string interval)
    {
        var normalized = interval.Trim().ToLowerInvariant();
        return normalized is not ("1m" or "1d");
    }

    public static bool RequiresWeeklyAggregation(string interval) => IsWeekly(interval);
}