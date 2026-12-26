namespace QuantTrading.TradingCalendar;

using QuantTrading.Domain;

public static class CustomFuturesContractMonths
{
    public static readonly IReadOnlyList<char> StandardLetters = ['F', 'G', 'H', 'J', 'K', 'M', 'N', 'Q', 'U', 'V', 'X', 'Z'];

    private static readonly Dictionary<char, int> LetterToMonth = StandardLetters
        .Select((letter, index) => (letter, Month: index + 1))
        .ToDictionary(x => x.letter, x => x.Month);

    public static IReadOnlyList<int> ResolveMonthNumbers(ContinuousFuturesConfig config)
    {
        if (config.ContractMonthLetters.Count > 0)
        {
            return config.ContractMonthLetters
                .Select(NormalizeLetter)
                .Where(l => LetterToMonth.ContainsKey(l))
                .Select(l => LetterToMonth[l])
                .Distinct()
                .Order()
                .ToList();
        }

        return config.ContractMonths.Count > 0
            ? config.ContractMonths.OrderBy(m => m).ToList()
            : StandardLetters.Select(l => LetterToMonth[l]).ToList();
    }

    public static IReadOnlyList<string> DefaultLettersFromDictionary(IEnumerable<int>? calendarMonths)
    {
        var months = calendarMonths?.ToHashSet() ?? [];
        if (months.Count == 0)
        {
            return StandardLetters.Select(c => c.ToString()).ToList();
        }

        return StandardLetters
            .Where(l => months.Contains(LetterToMonth[l]))
            .Select(c => c.ToString())
            .ToList();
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