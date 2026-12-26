namespace QuantTrading.TradingCalendar;

using QuantTrading.Domain;

public static class CustomFuturesContractMonths
{
    public static readonly IReadOnlyList<char> CmeStandardLetters = ['F', 'G', 'H', 'J', 'K', 'M', 'N', 'Q', 'U', 'V', 'X', 'Z'];

    public static readonly IReadOnlyList<char> TaifexStandardLetters =
        ['A', 'B', 'C', 'D', 'E', 'F', 'G', 'H', 'I', 'J', 'K', 'L'];

    /// <summary>Legacy alias for CME month letters.</summary>
    public static IReadOnlyList<char> StandardLetters => CmeStandardLetters;

    private static readonly Dictionary<char, int> CmeLetterToMonth = CmeStandardLetters
        .Select((letter, index) => (letter, Month: index + 1))
        .ToDictionary(x => x.letter, x => x.Month);

    private static readonly Dictionary<char, int> TaifexLetterToMonth = TaifexStandardLetters
        .Select((letter, index) => (letter, Month: index + 1))
        .ToDictionary(x => x.letter, x => x.Month);

    public static IReadOnlyList<int> ResolveMonthNumbers(ContinuousFuturesConfig config, string? exchange = null)
    {
        var scheme = FuturesMonthCodeSchemeResolver.Resolve(
            config.MonthCodeScheme,
            config.RootSymbol,
            exchange);

        if (config.ContractMonthLetters.Count > 0)
        {
            return config.ContractMonthLetters
                .Select(l => MapLetterToMonth(NormalizeLetter(l), scheme))
                .Where(m => m is >= 1 and <= 12)
                .Distinct()
                .Order()
                .ToList();
        }

        return config.ContractMonths.Count > 0
            ? config.ContractMonths.OrderBy(m => m).ToList()
            : (scheme == FuturesMonthCodeScheme.TaifexAToL
                ? TaifexStandardLetters
                : CmeStandardLetters).Select(l => MapLetterToMonth(l, scheme)).ToList();
    }

    public static IReadOnlyList<int> ResolveMonthNumbers(ContinuousFuturesConfig config) =>
        ResolveMonthNumbers(config, exchange: null);

    public static IReadOnlyList<string> DefaultLettersFromDictionary(
        IEnumerable<int>? calendarMonths,
        FuturesMonthCodeScheme scheme = FuturesMonthCodeScheme.CmeFToZ)
    {
        var letters = scheme == FuturesMonthCodeScheme.TaifexAToL ? TaifexStandardLetters : CmeStandardLetters;
        var map = scheme == FuturesMonthCodeScheme.TaifexAToL ? TaifexLetterToMonth : CmeLetterToMonth;
        var months = calendarMonths?.ToHashSet() ?? [];
        if (months.Count == 0)
        {
            return letters.Select(c => c.ToString()).ToList();
        }

        return letters
            .Where(l => months.Contains(map[l]))
            .Select(c => c.ToString())
            .ToList();
    }

    public static int MapLetterToMonth(char letter, FuturesMonthCodeScheme scheme)
    {
        var normalized = char.ToUpperInvariant(letter);
        var resolved = FuturesMonthCodeSchemeResolver.Resolve(scheme, symbolRoot: null);
        var map = resolved == FuturesMonthCodeScheme.TaifexAToL ? TaifexLetterToMonth : CmeLetterToMonth;
        return map.TryGetValue(normalized, out var month) ? month : 0;
    }

    private static char NormalizeLetter(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new FormatException("Contract month letter is required.");
        }

        return char.ToUpperInvariant(token.Trim()[0]);
    }
}