namespace QuantTrading.Backtest.BarHistorical;

using QuantTrading.Domain;

public static class TaipeiSessionBarFilter
{
    private static readonly TimeZoneInfo Taipei = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "Taipei Standard Time" : "Asia/Taipei");

    public static IReadOnlyList<Bar> Filter(IReadOnlyList<Bar> bars, string session)
    {
        var mode = session.Trim().ToLowerInvariant();
        if (mode is "all" or "both")
        {
            return bars;
        }

        return bars.Where(b => MatchesSession(b, mode)).ToList();
    }

    private static bool MatchesSession(Bar bar, string mode)
    {
        if (string.Equals(bar.BarType.Value, "1d", StringComparison.OrdinalIgnoreCase)
            || string.Equals(bar.BarType.Value, "1w", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var local = TimeZoneInfo.ConvertTimeFromUtc(
            DateTimeOffset.FromUnixTimeSeconds(bar.StartTimestamp.Value / 1_000_000_000L).UtcDateTime,
            Taipei);
        var minutes = local.Hour * 60 + local.Minute;
        var isDay = minutes is >= 8 * 60 + 45 and <= 13 * 60 + 45;
        var isNight = minutes is >= 15 * 60 or <= 5 * 60;
        return mode switch
        {
            "regular" => isDay,
            "afterhours" or "after_hours" => isNight,
            _ => true,
        };
    }
}