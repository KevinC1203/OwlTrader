namespace QuantTrading.TradingCalendar;

using QuantTrading.Domain;

public static class FuturesContractFormatJson
{
    public static FuturesMonthCodeScheme ParseMonthCodeScheme(string? raw) =>
        Normalize(raw) switch
        {
            "cme_f_to_z" or "cmefz" or "cmef_to_z" => FuturesMonthCodeScheme.CmeFToZ,
            "taifex_a_to_l" or "taifexatol" or "a_to_l" => FuturesMonthCodeScheme.TaifexAToL,
            "numeric" or "1_12" => FuturesMonthCodeScheme.Numeric,
            "auto" or "" or null => FuturesMonthCodeScheme.Auto,
            _ when Enum.TryParse<FuturesMonthCodeScheme>(raw, ignoreCase: true, out var parsed) => parsed,
            _ => FuturesMonthCodeScheme.Auto,
        };

    public static string FormatMonthCodeScheme(FuturesMonthCodeScheme scheme) =>
        scheme switch
        {
            FuturesMonthCodeScheme.CmeFToZ => "cme_f_to_z",
            FuturesMonthCodeScheme.TaifexAToL => "taifex_a_to_l",
            FuturesMonthCodeScheme.Numeric => "numeric",
            _ => "auto",
        };

    public static FuturesYearFormat ParseYearFormat(string? raw) =>
        Normalize(raw) switch
        {
            "four_digit" or "yyyy" or "4" => FuturesYearFormat.FourDigit,
            "two_digit" or "yy" or "2" => FuturesYearFormat.TwoDigit,
            "one_digit" or "y" or "1" => FuturesYearFormat.OneDigit,
            "auto" or "" or null => FuturesYearFormat.Auto,
            _ when Enum.TryParse<FuturesYearFormat>(raw, ignoreCase: true, out var parsed) => parsed,
            _ => FuturesYearFormat.Auto,
        };

    public static string FormatYearFormat(FuturesYearFormat format) =>
        format switch
        {
            FuturesYearFormat.FourDigit => "four_digit",
            FuturesYearFormat.TwoDigit => "two_digit",
            FuturesYearFormat.OneDigit => "one_digit",
            _ => "auto",
        };

    private static string Normalize(string? raw) => raw?.Trim().ToLowerInvariant() ?? string.Empty;
}