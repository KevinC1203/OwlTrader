namespace QuantTrading.TradingCalendar;

using System.Text.Json;

public static class TaifexInstrumentConfigValidator
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static InstrumentConfigValidationResult ValidateFile(string instrumentsPath, bool requireVerifiedForLive)
    {
        var errors = new List<string>();
        if (!File.Exists(instrumentsPath))
        {
            return InstrumentConfigValidationResult.Failure($"Instrument config not found: {instrumentsPath}");
        }

        using var stream = File.OpenRead(instrumentsPath);
        var doc = JsonSerializer.Deserialize<InstrumentsFile>(stream, JsonOptions);
        if (doc?.Products is null)
        {
            return InstrumentConfigValidationResult.Failure("Missing products array.");
        }

        foreach (var product in doc.Products)
        {
            var code = product.ProductCode ?? "(unknown)";
            if (string.IsNullOrWhiteSpace(product.ProductCode))
            {
                errors.Add("Product with empty productCode.");
                continue;
            }

            if (requireVerifiedForLive && product.Verified != true)
            {
                errors.Add($"{code}: verified must be true for live trading.");
            }

            var symbols = product.BrokerSymbols;
            if (requireVerifiedForLive && symbols is null)
            {
                errors.Add($"{code}: brokerSymbols required for live trading.");
                continue;
            }

            if (symbols is not null && requireVerifiedForLive)
            {
                if (string.IsNullOrWhiteSpace(symbols.Order))
                {
                    errors.Add($"{code}: brokerSymbols.order is required for live trading.");
                }

                if (string.IsNullOrWhiteSpace(symbols.MarketData))
                {
                    errors.Add($"{code}: brokerSymbols.marketData is required for live trading.");
                }

                if (string.IsNullOrWhiteSpace(symbols.Position))
                {
                    errors.Add($"{code}: brokerSymbols.position is required for live trading.");
                }

                if (string.IsNullOrWhiteSpace(symbols.Report))
                {
                    errors.Add($"{code}: brokerSymbols.report is required for live trading.");
                }
            }
        }

        return errors.Count == 0
            ? InstrumentConfigValidationResult.Success()
            : InstrumentConfigValidationResult.Failure(errors);
    }

    private sealed class InstrumentsFile
    {
        public List<ProductEntry>? Products { get; init; }
    }

    private sealed class ProductEntry
    {
        public string? ProductCode { get; init; }

        public bool? Verified { get; init; }

        public BrokerSymbolsEntry? BrokerSymbols { get; init; }
    }

    private sealed class BrokerSymbolsEntry
    {
        public string? Order { get; init; }

        public string? Report { get; init; }

        public string? MarketData { get; init; }

        public string? Position { get; init; }
    }
}

public sealed class InstrumentConfigValidationResult
{
    private InstrumentConfigValidationResult(bool isValid, IReadOnlyList<string> errors)
    {
        IsValid = isValid;
        Errors = errors;
    }

    public bool IsValid { get; }

    public IReadOnlyList<string> Errors { get; }

    public static InstrumentConfigValidationResult Success() =>
        new(true, Array.Empty<string>());

    public static InstrumentConfigValidationResult Failure(string error) =>
        new(false, [error]);

    public static InstrumentConfigValidationResult Failure(IEnumerable<string> errors) =>
        new(false, errors.ToList());
}