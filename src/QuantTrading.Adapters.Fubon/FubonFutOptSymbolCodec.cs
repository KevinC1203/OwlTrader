namespace QuantTrading.Adapters.Fubon;

using System.Globalization;
using System.Text.RegularExpressions;

/// <summary>Normalizes Fubon fut/opt ticker metadata for historical REST queries (SDK 2.5.0).</summary>
public static partial class FubonFutOptSymbolCodec
{
    public static (string Product, string? ContractMonth) NormalizeHistoricalMetadata(
        string symbol,
        FubonQuoteAssetClass assetClass,
        string? rawProduct,
        string? rawContractMonth)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);
        if (symbol.Contains('!', StringComparison.Ordinal))
        {
            return (ExtractContinuousProduct(symbol), ExtractContinuousAlias(symbol));
        }

        if (IsUsableProduct(rawProduct, symbol))
        {
            var month = NormalizeContractMonth(rawContractMonth, symbol, assetClass);
            return (rawProduct!.Trim().ToUpperInvariant(), month);
        }

        if (assetClass == FubonQuoteAssetClass.Option && TryParseOptionSymbol(symbol, out var optionProduct, out var optionMonth))
        {
            return (optionProduct, optionMonth);
        }

        if (TryParseFutureSymbol(symbol, out var futureProduct, out var futureMonth))
        {
            return (futureProduct, futureMonth);
        }

        var fallbackProduct = rawProduct ?? symbol;
        var fallbackMonth = NormalizeContractMonth(rawContractMonth, symbol, assetClass);
        return (fallbackProduct, fallbackMonth);
    }

    public static IReadOnlyList<FubonHistoryTick> SortTradesChronologically(IReadOnlyList<FubonHistoryTick> ticks)
    {
        if (ticks.Count <= 1)
        {
            return ticks;
        }

        return ticks
            .OrderBy(t => t.TimeMicros)
            .ThenBy(t => t.Serial)
            .ToList();
    }

    private static bool IsUsableProduct(string? rawProduct, string symbol) =>
        !string.IsNullOrWhiteSpace(rawProduct)
        && rawProduct.Length == 3
        && !string.Equals(rawProduct, symbol, StringComparison.OrdinalIgnoreCase);

    private static string? NormalizeContractMonth(string? raw, string symbol, FubonQuoteAssetClass assetClass)
    {
        if (!string.IsNullOrWhiteSpace(raw))
        {
            var trimmed = raw.Trim();
            if (ContinuousAliasRegex().IsMatch(trimmed) || MonthTokenRegex().IsMatch(trimmed))
            {
                return trimmed;
            }

            if (DateOnly.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out var endDate))
            {
                if (assetClass == FubonQuoteAssetClass.Option
                    && TryParseOptionSymbol(symbol, out _, out var optionMonth)
                    && optionMonth is not null)
                {
                    return optionMonth;
                }

                if (TryParseFutureSymbol(symbol, out _, out var futureMonth) && futureMonth is not null)
                {
                    return futureMonth;
                }

                return endDate.ToString("yyyyMM", CultureInfo.InvariantCulture);
            }
        }

        if (assetClass == FubonQuoteAssetClass.Option
            && TryParseOptionSymbol(symbol, out _, out var parsedOptionMonth))
        {
            return parsedOptionMonth;
        }

        if (TryParseFutureSymbol(symbol, out _, out var parsedFutureMonth))
        {
            return parsedFutureMonth;
        }

        return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
    }

    private static bool TryParseFutureSymbol(string symbol, out string product, out string? contractMonth)
    {
        product = string.Empty;
        contractMonth = null;
        if (symbol.Length < 5 || symbol.Contains('/', StringComparison.Ordinal))
        {
            return false;
        }

        product = symbol[..3].ToUpperInvariant();
        var monthCode = symbol[3];
        var yearDigit = symbol[4];
        if (!char.IsDigit(yearDigit) || monthCode is < 'A' or > 'L')
        {
            return false;
        }

        contractMonth = MonthCodeToYyyyMm(monthCode, yearDigit - '0');
        return true;
    }

    private static bool TryParseOptionSymbol(string symbol, out string product, out string? contractMonth)
    {
        product = string.Empty;
        contractMonth = null;
        var match = OptionSymbolRegex().Match(symbol);
        if (!match.Success)
        {
            return false;
        }

        product = match.Groups["product"].Value.ToUpperInvariant();
        var monthCode = match.Groups["month"].Value[0];
        var yearDigit = match.Groups["year"].Value[0] - '0';
        contractMonth = MonthCodeToYyyyMm(monthCode, yearDigit);
        return contractMonth is not null;
    }

    private static string ExtractContinuousProduct(string symbol)
    {
        var bang = symbol.IndexOf('!', StringComparison.Ordinal);
        if (bang <= 0)
        {
            return symbol;
        }

        var prefix = symbol[..bang];
        return prefix.Length > 0 && char.IsDigit(prefix[^1])
            ? prefix[..^1]
            : prefix;
    }

    private static string ExtractContinuousAlias(string symbol)
    {
        var bang = symbol.IndexOf('!', StringComparison.Ordinal);
        if (bang <= 0 || bang >= symbol.Length - 1)
        {
            return "1!";
        }

        var digit = symbol[bang - 1];
        return char.IsDigit(digit) ? $"{digit}!" : "1!";
    }

    private static string? MonthCodeToYyyyMm(char monthCode, int yearDigit)
    {
        int month;
        if (monthCode is >= 'A' and <= 'L')
        {
            month = monthCode - 'A' + 1;
        }
        else if (monthCode is >= 'M' and <= 'X')
        {
            month = monthCode - 'M' + 1;
        }
        else
        {
            return null;
        }

        if (month is < 1 or > 12)
        {
            return null;
        }

        var decade = DateTime.UtcNow.Year / 10 * 10;
        var year = decade + yearDigit;
        if (year < DateTime.UtcNow.Year - 1)
        {
            year += 10;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{year:D4}{month:D2}");
    }

    [GeneratedRegex(@"^[123]!$", RegexOptions.CultureInvariant)]
    private static partial Regex ContinuousAliasRegex();

    [GeneratedRegex(@"^(\d{6}|\d{6}W\d|\d{6}F\d|\d{6}/\d{6})$", RegexOptions.CultureInvariant)]
    private static partial Regex MonthTokenRegex();

    [GeneratedRegex(
        @"^(?<product>[A-Z]{3})(?<strike>\d+)(?<month>[A-X])(?<year>\d)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex OptionSymbolRegex();
}