namespace QuantTrading.Charts.Settings;

using System.Text.RegularExpressions;
using QuantTrading.DataCatalog.Storage;

public static partial class SymbolListImportValidation
{
    private static readonly char[] ForbiddenSymbolChars = [';', ':', '='];

    [GeneratedRegex(@"[\x00-\x1F\x7F]")]
    private static partial Regex ControlCharactersPattern();

    public static string ResolveDataSource(string? rowDataSource, string defaultSourceId)
    {
        if (string.IsNullOrWhiteSpace(rowDataSource))
        {
            if (!CatalogDataSourceIds.IsKnown(defaultSourceId))
            {
                throw new InvalidDataException(
                    $"Default data source '{defaultSourceId}' is not supported. Use custom, fubon, or taifex.");
            }

            return CatalogDataSourceIds.Normalize(defaultSourceId);
        }

        var normalized = CatalogDataSourceIds.Normalize(rowDataSource);
        if (!CatalogDataSourceIds.IsKnown(normalized))
        {
            throw new InvalidDataException(
                $"Data source '{rowDataSource}' is not supported. Use custom, fubon, or taifex.");
        }

        return normalized;
    }

    public static void ValidateSymbolNameOrThrow(string symbolName)
    {
        if (string.IsNullOrWhiteSpace(symbolName))
        {
            throw new InvalidDataException("Symbol is required.");
        }

        var symbol = symbolName.Trim();
        if (ControlCharactersPattern().IsMatch(symbol))
        {
            throw new InvalidDataException($"Symbol '{symbol}' contains invalid control characters.");
        }

        foreach (var c in ForbiddenSymbolChars)
        {
            if (symbol.Contains(c, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Symbol '{symbol}' cannot contain '{c}'.");
            }
        }
    }
}