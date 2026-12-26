namespace QuantTrading.Application.Taifex;

using QuantTrading.TradingCalendar;

public sealed class TaifexRptInstrumentResolver
{
    private readonly TaifexMarketDataSpecLookup _lookup;

    public TaifexRptInstrumentResolver(TaifexMarketDataSpecLookup lookup) =>
        _lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));

    public bool TryResolve(string productCode, string expiryToken, out ResolvedTaifexRptInstrument resolved)
    {
        resolved = null!;
        var product = productCode.Trim().ToUpperInvariant();
        var expiry = expiryToken.Trim();
        if (expiry.Length != 6 || !expiry.All(char.IsDigit))
        {
            return false;
        }

        var prefix = _lookup.TryGetMarketDataPrefixForProductCode(product);
        if (string.IsNullOrWhiteSpace(prefix))
        {
            return false;
        }

        string instrumentId;
        try
        {
            instrumentId = TaifexBrokerContractCodec.FormatMarketDataSymbol(prefix, expiry);
        }
        catch (ArgumentException)
        {
            return false;
        }

        var spec = _lookup.TryGetForProductCode(product);
        var storageCode = $"{product}-{expiry}";
        resolved = new ResolvedTaifexRptInstrument(
            storageCode,
            instrumentId,
            product,
            prefix,
            expiry,
            spec?.Name ?? storageCode);
        return true;
    }
}

public sealed record ResolvedTaifexRptInstrument(
  string StorageCode,
  string BrokerMarketDataSymbol,
  string ProductCode,
  string MarketDataPrefix,
  string ExpiryYyyyMm,
  string DisplayName);