namespace QuantTrading.DataCatalog.Taifex;

using System.Globalization;

public sealed record TaifexDailySalesRptRow(
    DateOnly TradeDate,
    string ProductCode,
    string ExpiryToken,
    TimeOnly TradeTime,
    decimal Price,
    decimal ContractVolume);

public sealed class TaifexRptParseResult
{
    public required IReadOnlyList<TaifexDailySalesRptRow> Rows { get; init; }

    public int SkippedSpreadRows { get; init; }

    public int SkippedHeaderOrInvalidRows { get; init; }
}

public static class TaifexDailySalesRptParser
{
    public static TaifexRptParseResult ParseText(string text, string? productFilter = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        TaifexEncoding.EnsureRegistered();
        var rows = new List<TaifexDailySalesRptRow>();
        var skippedSpread = 0;
        var skippedInvalid = 0;
        var filter = string.IsNullOrWhiteSpace(productFilter) ? null : productFilter.Trim().ToUpperInvariant();

        foreach (var rawLine in text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.Contains("成交日期", StringComparison.Ordinal)
                || line.StartsWith("Trade", StringComparison.OrdinalIgnoreCase))
            {
                skippedInvalid++;
                continue;
            }

            var parts = SplitCsvLine(line);
            if (parts.Count < 6)
            {
                skippedInvalid++;
                continue;
            }

            var expiry = parts[2].Trim();
            if (expiry.Contains('/', StringComparison.Ordinal))
            {
                skippedSpread++;
                continue;
            }

            var product = parts[1].Trim().ToUpperInvariant();
            if (filter is not null && !string.Equals(product, filter, StringComparison.Ordinal))
            {
                continue;
            }

            if (!TryParseTradeDate(parts[0], out var tradeDate)
                || !TryParseTradeTime(parts[3], out var tradeTime)
                || !decimal.TryParse(parts[4].Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var price)
                || !TryParseVolume(parts[5], out var volume))
            {
                skippedInvalid++;
                continue;
            }

            rows.Add(new TaifexDailySalesRptRow(tradeDate, product, expiry, tradeTime, price, volume));
        }

        return new TaifexRptParseResult
        {
            Rows = rows,
            SkippedSpreadRows = skippedSpread,
            SkippedHeaderOrInvalidRows = skippedInvalid,
        };
    }

    public static TaifexRptParseResult ParseBytes(ReadOnlySpan<byte> bytes, string? productFilter = null)
    {
        TaifexEncoding.EnsureRegistered();
        var text = TaifexEncoding.Big5.GetString(bytes);
        return ParseText(text, productFilter);
    }

    private static bool TryParseTradeDate(string token, out DateOnly date)
    {
        date = default;
        var t = token.Trim();
        if (t.Length != 8
            || !int.TryParse(t[..4], out var y)
            || !int.TryParse(t[4..6], out var m)
            || !int.TryParse(t[6..], out var d))
        {
            return false;
        }

        try
        {
            date = new DateOnly(y, m, d);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private static bool TryParseTradeTime(string token, out TimeOnly time)
    {
        time = default;
        var digits = new string(token.Where(char.IsDigit).ToArray());
        if (digits.Length is < 5 or > 6)
        {
            return false;
        }

        digits = digits.PadLeft(6, '0');
        if (!int.TryParse(digits[..2], out var h)
            || !int.TryParse(digits[2..4], out var m)
            || !int.TryParse(digits[4..], out var s))
        {
            return false;
        }

        try
        {
            time = new TimeOnly(h, m, s);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private static bool TryParseVolume(string token, out decimal volume)
    {
        volume = 0;
        if (!decimal.TryParse(token.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var raw)
            || raw <= 0)
        {
            return false;
        }

        volume = Math.Max(1m, raw / 2m);
        return true;
    }

    private static List<string> SplitCsvLine(string line)
    {
        var parts = new List<string>();
        var current = new System.Text.StringBuilder();
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == ',')
            {
                parts.Add(current.ToString());
                current.Clear();
                continue;
            }

            current.Append(ch);
        }

        parts.Add(current.ToString());
        return parts;
    }
}