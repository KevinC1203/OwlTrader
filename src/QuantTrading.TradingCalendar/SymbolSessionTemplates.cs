namespace QuantTrading.TradingCalendar;

using QuantTrading.Domain;

public static class SymbolSessionTemplates
{
    public const string TaifexDayNight = "taifex-day-night";
    public const string TaifexDayOnly = "taifex-day-only";
    public const string TwseCash = "twse-cash";
    public const string CmeEs = "cme-es";

    public static IReadOnlyList<TradingSessionRule> Resolve(string templateId) => templateId switch
    {
        TaifexDayNight =>
        [
            new TradingSessionRule
            {
                OpenDay = DayOfWeek.Monday,
                OpenTime = new TimeOnly(8, 45),
                CloseDay = DayOfWeek.Monday,
                CloseTime = new TimeOnly(13, 45),
                SessionEnd = true,
                Label = "日盤",
            },
            new TradingSessionRule
            {
                OpenDay = DayOfWeek.Monday,
                OpenTime = new TimeOnly(15, 0),
                CloseDay = DayOfWeek.Tuesday,
                CloseTime = new TimeOnly(5, 0),
                SessionEnd = false,
                Label = "夜盤",
            },
        ],
        TaifexDayOnly =>
        [
            new TradingSessionRule
            {
                OpenDay = DayOfWeek.Monday,
                OpenTime = new TimeOnly(8, 45),
                CloseDay = DayOfWeek.Monday,
                CloseTime = new TimeOnly(13, 45),
                SessionEnd = true,
                Label = "日盤",
            },
        ],
        TwseCash =>
        [
            new TradingSessionRule
            {
                OpenDay = DayOfWeek.Monday,
                OpenTime = new TimeOnly(9, 0),
                CloseDay = DayOfWeek.Monday,
                CloseTime = new TimeOnly(13, 30),
                SessionEnd = true,
                Label = "現股",
            },
        ],
        CmeEs =>
        [
            new TradingSessionRule
            {
                OpenDay = DayOfWeek.Sunday,
                OpenTime = new TimeOnly(17, 0),
                CloseDay = DayOfWeek.Monday,
                CloseTime = new TimeOnly(16, 0),
                SessionEnd = true,
                Label = "CME",
            },
        ],
        _ => throw new ArgumentOutOfRangeException(nameof(templateId), templateId, "Unknown session template."),
    };
}