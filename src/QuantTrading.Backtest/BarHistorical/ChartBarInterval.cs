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
            "5m" => 5,
            "15m" => 15,
            "30m" => 30,
            "60m" or "1h" => 60,
            "1d" => 24 * 60,
            _ => 0,
        };
        return minutes > 0;
    }

    public static BarType ToStorageBarType(string interval) =>
        interval.Trim().ToLowerInvariant() switch
        {
            "1d" => BarAggregation.OneDay,
            _ => BarAggregation.OneMinute,
        };

    public static bool RequiresResample(string interval) =>
        interval.Trim().ToLowerInvariant() is not ("1m" or "1d");
}