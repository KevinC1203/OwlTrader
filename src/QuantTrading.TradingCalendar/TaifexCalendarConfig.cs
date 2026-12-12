namespace QuantTrading.TradingCalendar;

public sealed class TaifexCalendarConfig
{
    public required string Version { get; init; }

    public required string CalendarId { get; init; }

    public required string TimeZone { get; init; }

    public List<string> Holidays { get; init; } = [];

    public List<string> SpecialTradingDays { get; init; } = [];

    public required TaifexSessionConfig Sessions { get; init; }
}

public sealed class TaifexSessionConfig
{
    public required string DayOpen { get; init; }

    public required string DayClose { get; init; }

    public required string NightOpen { get; init; }

    public required string NightClose { get; init; }
}