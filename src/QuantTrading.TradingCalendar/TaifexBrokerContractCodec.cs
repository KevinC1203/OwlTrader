namespace QuantTrading.TradingCalendar;

/// <summary>Maps TAIFEX yyyyMM expiries to Fubon-style market-data symbols (e.g. TX202701 → TXFA7).</summary>
public static class TaifexBrokerContractCodec
{
    private static readonly char[] MonthLetters =
        ['A', 'B', 'C', 'D', 'E', 'F', 'G', 'H', 'I', 'J', 'K', 'L'];

    public static string FormatContractCode(string expiryYyyyMm)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expiryYyyyMm);
        if (expiryYyyyMm.Length != 6
            || !int.TryParse(expiryYyyyMm[..4], out var year)
            || !int.TryParse(expiryYyyyMm[4..], out var month)
            || month is < 1 or > 12)
        {
            throw new ArgumentException($"Invalid expiry yyyyMM: {expiryYyyyMm}", nameof(expiryYyyyMm));
        }

        var letter = MonthLetters[month - 1];
        var yearDigit = year % 10;
        return $"{letter}{yearDigit}";
    }

    public static string FormatMarketDataSymbol(string productMarketDataPrefix, string expiryYyyyMm)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(productMarketDataPrefix);
        return $"{productMarketDataPrefix.Trim()}{FormatContractCode(expiryYyyyMm)}";
    }

    public static string FormatCalendarSpreadMarketDataSymbol(
        string productMarketDataPrefix,
        string nearExpiryYyyyMm,
        string farExpiryYyyyMm)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(productMarketDataPrefix);
        var nearCode = FormatContractCode(nearExpiryYyyyMm);
        var farCode = FormatContractCode(farExpiryYyyyMm);
        return $"{productMarketDataPrefix.Trim()}{nearCode}/{farCode}";
    }
}