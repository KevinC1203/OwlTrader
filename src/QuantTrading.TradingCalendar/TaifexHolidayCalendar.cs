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
        return FromJson(json);
    }

    public static TaifexHolidayCalendar LoadFromDirectory(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        if (!Directory.Exists(directoryPath))
        {
            throw new DirectoryNotFoundException($"Holiday config directory not found: {directoryPath}");
        }

        var holidays = new HashSet<DateOnly>();
        foreach (var file in Directory.EnumerateFiles(directoryPath, "taifex-holidays-*.json"))
        {
            var calendar = FromJson(File.ReadAllText(file));
            foreach (var day in calendar.EnumerateHolidays())
            {
                holidays.Add(day);
            }
        }

        if (holidays.Count == 0)
        {
            throw new InvalidDataException($"No taifex-holidays-*.json files found in {directoryPath}.");
        }

        return new TaifexHolidayCalendar(holidays);
    }

    public IEnumerable<DateOnly> EnumerateHolidays() => _holidays.ToList();

    private static TaifexHolidayCalendar FromJson(string json)
    {
        var doc = JsonSerializer.Deserialize<HolidayFile>(json, JsonOptions)
            ?? throw new InvalidDataException("Invalid holiday calendar JSON.");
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