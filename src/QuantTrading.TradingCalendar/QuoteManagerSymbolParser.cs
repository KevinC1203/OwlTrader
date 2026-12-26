namespace QuantTrading.TradingCalendar;

using System.Globalization;
using System.Text.RegularExpressions;

/// <summary>
/// MultiCharts QuoteManager-style symbol root and contract month/year parsing.
/// </summary>
public static partial class QuoteManagerSymbolParser
{
    public sealed record ParseResult(
        string SymbolRoot,
        bool IsFuturesContract,
        int? ExpiryYear,
        int? ExpiryMonth,
        string? Suffix);

    private static readonly Dictionary<char, int> LetterMonth = new()
    {
        ['F'] = 1,
        ['G'] = 2,
        ['H'] = 3,
        ['J'] = 4,
        ['K'] = 5,
        ['M'] = 6,
        ['N'] = 7,
        ['Q'] = 8,
        ['U'] = 9,
        ['V'] = 10,
        ['X'] = 11,
        ['Z'] = 12,
    };

    private static readonly Dictionary<string, int> AbbrevMonth = new(StringComparer.OrdinalIgnoreCase)
    {
        ["JAN"] = 1,
        ["FEB"] = 2,
        ["MAR"] = 3,
        ["APR"] = 4,
        ["MAY"] = 5,
        ["JUN"] = 6,
        ["JUL"] = 7,
        ["AUG"] = 8,
        ["SEP"] = 9,
        ["OCT"] = 10,
        ["NOV"] = 11,
        ["DEC"] = 12,
    };

    public static ParseResult Parse(string symbolName, int referenceYear = 0)
    {
        if (string.IsNullOrWhiteSpace(symbolName))
        {
            throw new ArgumentException("Symbol name is required.", nameof(symbolName));
        }

        var raw = symbolName.Trim().ToUpperInvariant();
        if (raw.StartsWith('@'))
        {
            raw = raw[1..];
        }

        var dashYyyymm = TryParseRootDashYyyymm(raw);
        if (dashYyyymm is not null)
        {
            return dashYyyymm;
        }

        if (!raw.Contains(' ', StringComparison.Ordinal))
        {
            var tight = TryParseConcatenatedContract(raw, referenceYear);
            if (tight is not null)
            {
                return tight;
            }
        }

        var template = TryParseTemplate(raw, referenceYear);
        if (template is not null)
        {
            return template;
        }

        return new ParseResult(raw, IsFuturesContract: false, null, null, null);
    }

    private static ParseResult? TryParseConcatenatedContract(string raw, int referenceYear)
    {
        var suffix = string.Empty;
        var core = raw;
        var suffixMatch = SuffixPattern().Match(raw);
        if (suffixMatch.Success)
        {
            suffix = suffixMatch.Value;
            core = raw[..^suffix.Length];
        }

        if (core.Length < 3)
        {
            return null;
        }

        var yearMatch = YearSuffixPattern().Match(core);
        if (!yearMatch.Success)
        {
            return null;
        }

        var yearToken = yearMatch.Groups["year"].Value;
        var head = core[..^yearToken.Length];
        if (head.Length < 2)
        {
            return null;
        }

        var monthToken = head[^1].ToString();
        var root = head[..^1];
        if (!TryResolveMonth(monthToken, out var month))
        {
            return null;
        }

        if (!TryResolveYear(yearToken, referenceYear, out var year))
        {
            return null;
        }

        return new ParseResult(root, true, year, month, string.IsNullOrEmpty(suffix) ? null : suffix);
    }

    public static string InferSymbolRoot(string symbolName) => Parse(symbolName).SymbolRoot;

    private static ParseResult? TryParseRootDashYyyymm(string raw)
    {
        var m = RootDashYyyymmPattern().Match(raw);
        if (!m.Success)
        {
            return null;
        }

        var root = m.Groups["root"].Value;
        var yyyymm = m.Groups["yyyymm"].Value;
        if (!int.TryParse(yyyymm[..4], NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            || !int.TryParse(yyyymm[4..], NumberStyles.None, CultureInfo.InvariantCulture, out var month)
            || month is < 1 or > 12)
        {
            return null;
        }

        return new ParseResult(root, true, year, month, null);
    }

    private static ParseResult? TryParseTemplate(string raw, int referenceYear)
    {
        var m = FuturesTemplatePattern().Match(raw);
        if (!m.Success)
        {
            return null;
        }

        var root = m.Groups["root"].Value;
        var monthToken = m.Groups["month"].Value;
        var yearToken = m.Groups["year"].Value;
        var suffix = m.Groups["suffix"].Success ? m.Groups["suffix"].Value : null;

        if (!TryResolveMonth(monthToken, out var month))
        {
            return null;
        }

        if (!TryResolveYear(yearToken, referenceYear, out var year))
        {
            return null;
        }

        return new ParseResult(root, true, year, month, suffix);
    }

    private static bool TryResolveMonth(string token, out int month)
    {
        month = 0;
        if (token.Length == 1 && LetterMonth.TryGetValue(token[0], out month))
        {
            return true;
        }

        if (token.Length == 1 && TryResolveTaiwanMonthLetter(token[0], out month))
        {
            return true;
        }

        if (token.Length == 3 && AbbrevMonth.TryGetValue(token, out month))
        {
            return true;
        }

        if (token.Length == 2
            && int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out month)
            && month is >= 1 and <= 12)
        {
            return true;
        }

        return false;
    }

    private static bool TryResolveYear(string token, int referenceYear, out int year)
    {
        year = 0;
        if (!int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
        {
            return false;
        }

        year = token.Length switch
        {
            4 => parsed,
            2 => 2000 + parsed,
            1 => ResolveOneDigitYear(parsed, referenceYear),
            _ => 0,
        };
        return year >= 1990 && year <= 2099;
    }

    private static bool TryResolveTaiwanMonthLetter(char letter, out int month)
    {
        month = 0;
        if (letter is < 'A' or > 'L')
        {
            return false;
        }

        month = letter - 'A' + 1;
        return true;
    }

    public static int ResolveOneDigitYear(int digit, int referenceYear)
    {
        if (digit is < 0 or > 9)
        {
            throw new ArgumentOutOfRangeException(nameof(digit));
        }

        var refYear = referenceYear > 0 ? referenceYear : DateTime.UtcNow.Year;
        var decade = refYear / 10 * 10;
        var candidate = decade + digit;
        if (candidate < refYear - 5)
        {
            candidate += 10;
        }

        return candidate;
    }

    [GeneratedRegex(@"^(?<root>[A-Z][A-Z0-9]*)-(?<yyyymm>\d{6})$", RegexOptions.CultureInvariant)]
    private static partial Regex RootDashYyyymmPattern();

    [GeneratedRegex(
        @"^(?<root>[A-Z][A-Z0-9]*)\s*(?<month>[FGHJKMNQUVXZ]|[A-L]|\d{2}|JAN|FEB|MAR|APR|MAY|JUN|JUL|AUG|SEP|OCT|NOV|DEC)\s*(?<year>\d{1,4})(?<suffix>(?:[/-][A-Z0-9]{2,}))?$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex FuturesTemplatePattern();

    [GeneratedRegex(@"(?<suffix>(?:[/-][A-Z0-9]{2,}))$", RegexOptions.CultureInvariant)]
    private static partial Regex SuffixPattern();

    [GeneratedRegex(@"(?<year>\d{1,4})$", RegexOptions.CultureInvariant)]
    private static partial Regex YearSuffixPattern();
}