namespace QuantTrading.TradingCalendar;

using System.Globalization;
using System.Text.Json;
using QuantTrading.Abstractions;
using QuantTrading.Domain;

/// <summary>TAIFEX trading-day and session resolution (ADR-009).</summary>
public sealed class TaifexTradingCalendar : ITradingCalendar
{
    private readonly TimeZoneInfo _timeZone;
    private readonly TimeOnly _dayOpen;
    private readonly TimeOnly _dayClose;
    private readonly TimeOnly _nightOpen;
    private readonly TimeOnly _nightClose;
    private readonly HashSet<DateOnly> _holidays;
    private readonly HashSet<DateOnly> _specialTradingDays;

    public TaifexTradingCalendar(TaifexCalendarConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (string.IsNullOrWhiteSpace(config.Version))
        {
            throw new ArgumentException("Calendar version is required.", nameof(config));
        }

        CalendarId = new TradingCalendarId(config.CalendarId);
        _timeZone = TimeZoneInfo.FindSystemTimeZoneById(config.TimeZone);
        _dayOpen = ParseTime(config.Sessions.DayOpen);
        _dayClose = ParseTime(config.Sessions.DayClose);
        _nightOpen = ParseTime(config.Sessions.NightOpen);
        _nightClose = ParseTime(config.Sessions.NightClose);
        _holidays = ParseDates(config.Holidays);
        _specialTradingDays = ParseDates(config.SpecialTradingDays);
    }

    public TradingCalendarId CalendarId { get; }

    public static TaifexTradingCalendar LoadFromJson(string json)
    {
        var config = JsonSerializer.Deserialize<TaifexCalendarConfig>(json, JsonSerializerOptions)
            ?? throw new InvalidOperationException("Failed to deserialize trading calendar JSON.");
        return new TaifexTradingCalendar(config);
    }

    public static TaifexTradingCalendar LoadFromFile(string path)
    {
        var json = File.ReadAllText(path);
        return LoadFromJson(json);
    }

    public bool TryResolveSession(
        long utcNanoseconds,
        out DateOnly tradingDate,
        out TradingMarketType marketType)
    {
        tradingDate = default;
        marketType = TradingMarketType.Unknown;

        var instant = DateTimeOffset.FromUnixTimeMilliseconds(utcNanoseconds / 1_000_000);
        var local = TimeZoneInfo.ConvertTime(instant, _timeZone);
        var localDate = DateOnly.FromDateTime(local.DateTime);
        var localTime = TimeOnly.FromDateTime(local.DateTime);

        if (IsNightTail(localTime))
        {
            if (!IsTradingDay(localDate))
            {
                return false;
            }

            tradingDate = localDate;
            marketType = TradingMarketType.FutureNight;
            return true;
        }

        if (IsNightEvening(localTime))
        {
            var next = GetNextTradingDay(localDate);
            tradingDate = next;
            marketType = TradingMarketType.FutureNight;
            return IsTradingDay(next);
        }

        if (localTime >= _dayOpen && localTime < _dayClose)
        {
            if (!IsTradingDay(localDate))
            {
                return false;
            }

            tradingDate = localDate;
            marketType = TradingMarketType.FutureDay;
            return true;
        }

        return false;
    }

    public bool IsTradingDay(DateOnly tradingDate)
    {
        if (_specialTradingDays.Contains(tradingDate))
        {
            return true;
        }

        if (_holidays.Contains(tradingDate))
        {
            return false;
        }

        return tradingDate.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday;
    }

    public DateOnly GetNextTradingDay(DateOnly tradingDate)
    {
        var cursor = tradingDate;
        for (var i = 0; i < 366; i++)
        {
            cursor = cursor.AddDays(1);
            if (IsTradingDay(cursor))
            {
                return cursor;
            }
        }

        throw new InvalidOperationException("No trading day found within 366 days.");
    }

    public int CountTradingDaysBetween(DateOnly fromTradingDate, DateOnly toTradingDate)
    {
        if (toTradingDate < fromTradingDate)
        {
            return 0;
        }

        var count = 0;
        var cursor = fromTradingDate;
        while (cursor < toTradingDate)
        {
            cursor = cursor.AddDays(1);
            if (IsTradingDay(cursor))
            {
                count++;
            }
        }

        return count;
    }

    private bool IsNightTail(TimeOnly localTime) => localTime < _nightClose;

    private bool IsNightEvening(TimeOnly localTime) => localTime >= _nightOpen;

    private static TimeOnly ParseTime(string value) =>
        TimeOnly.Parse(value, CultureInfo.InvariantCulture);

    private static HashSet<DateOnly> ParseDates(IEnumerable<string> values)
    {
        var set = new HashSet<DateOnly>();
        foreach (var value in values)
        {
            set.Add(DateOnly.Parse(value, CultureInfo.InvariantCulture));
        }

        return set;
    }

    private static readonly JsonSerializerOptions JsonSerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };
}