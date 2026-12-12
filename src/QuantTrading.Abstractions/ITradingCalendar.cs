using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

public enum TradingSessionKind
{
    Unknown = 0,
    Day = 1,
    Night = 2,
}

public sealed record ProductSessionSchedule
{
    public required TimeOnly DaySessionOpen { get; init; }

    public required TimeOnly DaySessionClose { get; init; }

    public TimeOnly? NightSessionOpen { get; init; }

    public TimeOnly? NightSessionClose { get; init; }

    public static ProductSessionSchedule FromTaifexStrings(IReadOnlyList<string> day, IReadOnlyList<string>? night)
    {
        if (day.Count != 2)
        {
            throw new ArgumentException("Day session requires open and close times.", nameof(day));
        }

        var schedule = new ProductSessionSchedule
        {
            DaySessionOpen = TimeOnly.Parse(day[0]),
            DaySessionClose = TimeOnly.Parse(day[1]),
        };

        if (night is { Count: 2 })
        {
            return schedule with
            {
                NightSessionOpen = TimeOnly.Parse(night[0]),
                NightSessionClose = TimeOnly.Parse(night[1]),
            };
        }

        return schedule;
    }
}

public interface ITradingCalendar
{
    bool IsTradingDay(DateOnly calendarDate);

    DateOnly GetTradingDate(UtcNanoseconds utcTime);

    TradingSessionKind GetSessionKind(UtcNanoseconds utcTime, ProductSessionSchedule schedule);

    bool IsContinuousTrading(UtcNanoseconds utcTime, ProductSessionSchedule schedule);
}