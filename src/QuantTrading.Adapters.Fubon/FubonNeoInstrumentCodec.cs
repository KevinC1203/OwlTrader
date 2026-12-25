namespace QuantTrading.Adapters.Fubon;

using QuantTrading.Abstractions;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public static class FubonNeoInstrumentCodec
{
    public static InstrumentId FromBrokerSymbol(
        string symbol,
        string expiryDate,
        IInstrumentSpecificationSource? specifications = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);
        ArgumentException.ThrowIfNullOrWhiteSpace(expiryDate);
        var normalizedExpiry = expiryDate.Replace("/", string.Empty, StringComparison.Ordinal).Trim();
        if (specifications is TaifexInstrumentSpecificationSource taifex
            && taifex.TryMapBrokerReportSymbol(symbol.Trim(), normalizedExpiry) is { } mapped)
        {
            return mapped;
        }

        return new InstrumentId($"{symbol.Trim()}-{normalizedExpiry}");
    }

    public static (string Product, string ExpiryYyyyMm) SplitOutright(InstrumentId instrumentId)
    {
        var value = instrumentId.Value;
        var dash = value.IndexOf('-', StringComparison.Ordinal);
        if (dash <= 0 || dash >= value.Length - 1)
        {
            throw new InvalidOperationException($"Instrument {value} is not an outright contract.");
        }

        return (value[..dash], value[(dash + 1)..]);
    }
}