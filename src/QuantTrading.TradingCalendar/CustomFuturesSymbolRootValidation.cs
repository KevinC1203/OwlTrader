namespace QuantTrading.TradingCalendar;

public static class CustomFuturesSymbolRootValidation
{
    private static readonly char[] Forbidden = [';', ':', '=', '_'];

    public static void ValidateOrThrow(string? symbolRoot)
    {
        if (string.IsNullOrWhiteSpace(symbolRoot))
        {
            throw new InvalidOperationException("SymbolRoot is required for Custom Futures.");
        }

        var root = symbolRoot.Trim();
        foreach (var c in Forbidden)
        {
            if (root.Contains(c, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"SymbolRoot '{root}' cannot contain '{c}' for Custom Futures.");
            }
        }
    }

    public static bool IsValid(string? symbolRoot)
    {
        try
        {
            ValidateOrThrow(symbolRoot);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}