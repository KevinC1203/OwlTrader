namespace QuantTrading.Charts;

public static class ChartTradePointBarAligner
{
    public static long IntervalToSeconds(string barType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(barType);
        return barType.Trim().ToLowerInvariant() switch
        {
            "1m" => 60,
            "5m" => 300,
            "15m" => 900,
            "1h" => 3_600,
            "1d" => 86_400,
            _ => string.Equals(ChartBarMapper.IntervalToBarType(barType).Value, "1d", StringComparison.OrdinalIgnoreCase)
                ? 86_400
                : 60,
        };
    }

    public static long SnapToBarOpen(long timeUtcSeconds, long intervalSeconds)
    {
        if (intervalSeconds <= 0)
        {
            return timeUtcSeconds;
        }

        var aligned = timeUtcSeconds - (timeUtcSeconds % intervalSeconds);
        return aligned < 0 ? 0 : aligned;
    }

    public static IReadOnlyList<ChartTradePointDto> AlignAndSort(
        IEnumerable<ChartTradePointDto> points,
        string barType)
    {
        ArgumentNullException.ThrowIfNull(points);
        var intervalSeconds = IntervalToSeconds(barType);
        return points
            .Select(point => point with { TimeUtcSeconds = SnapToBarOpen(point.TimeUtcSeconds, intervalSeconds) })
            .OrderBy(point => point.TimeUtcSeconds)
            .ThenBy(point => point.Kind)
            .ThenBy(point => point.Label, StringComparer.Ordinal)
            .ToList();
    }
}