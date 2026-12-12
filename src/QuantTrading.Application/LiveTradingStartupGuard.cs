namespace QuantTrading.Application;

using QuantTrading.Risk;
using QuantTrading.TradingCalendar;

public static class LiveTradingStartupGuard
{
    public static void ValidateOrThrow(LiveTradingConfigPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var instruments = TaifexInstrumentConfigValidator.ValidateFile(
            paths.InstrumentsConfigPath,
            requireVerifiedForLive: true);
        if (!instruments.IsValid)
        {
            throw new InvalidOperationException(
                "Live startup blocked: instrument config invalid. "
                + string.Join(" ", instruments.Errors));
        }

        _ = RiskLimitsFile.LoadRequired(paths.RiskLimitsPath);
        _ = TaifexHolidayCalendar.LoadFromFile(paths.HolidayCalendarPath);
    }
}

public sealed record LiveTradingConfigPaths
{
    public required string InstrumentsConfigPath { get; init; }

    public required string RiskLimitsPath { get; init; }

    public required string HolidayCalendarPath { get; init; }
}