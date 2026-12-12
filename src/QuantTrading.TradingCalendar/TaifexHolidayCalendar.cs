namespace QuantTrading.TradingCalendar;

using System.Text.Json;

public sealed class TaifexHolidayCalendar
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly HashSet<DateOnly> _holidays;

    private TaifexHolidayCalendar(HashSet<DateOnly> holidays) => _holidays = holidays;

    public static TaifexHolidayCalendar LoadFromFile(string path)
    {
        var json = File.ReadAllText(path);
        var doc = JsonSerializer.Deserialize<HolidayFile>(json, JsonOptions)
            ?? throw new InvalidDataException($"Invalid holiday file: {path}");
        var holidays = new HashSet<DateOnly>();
        foreach (var entry in doc.Holidays ?? [])
        {
            if (DateOnly.TryParse(entry.Date, out var date))
            {
                holidays.Add(date);
            }
        }

        return new TaifexHolidayCalendar(holidays);
    }

    public bool IsHoliday(DateOnly date) => _holidays.Contains(date);

    public bool IsWeekend(DateOnly date) =>
        date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

    public bool IsTradingDay(DateOnly date) => !IsWeekend(date) && !IsHoliday(date);

    public DateOnly GetNextTradingDay(DateOnly fromExclusive)
    {
        var cursor = fromExclusive.AddDays(1);
        while (!IsTradingDay(cursor))
        {
            cursor = cursor.AddDays(1);
        }

        return cursor;
    }

    private sealed class HolidayFile
    {
        public List<HolidayEntry>? Holidays { get; init; }
    }

    private sealed class HolidayEntry
    {
        public string? Date { get; init; }
    }
}