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

    public static InstrumentId FromBrokerSpreadSymbol(
        string symbolLeg1,
        string expiryDateLeg1,
        string symbolLeg2,
        string expiryDateLeg2,
        IInstrumentSpecificationSource? specifications = null)
    {
        var leg1 = FromBrokerSymbol(symbolLeg1, expiryDateLeg1, specifications);
        ArgumentException.ThrowIfNullOrWhiteSpace(symbolLeg2);
        ArgumentException.ThrowIfNullOrWhiteSpace(expiryDateLeg2);
        var normalizedExpiry2 = expiryDateLeg2.Replace("/", string.Empty, StringComparison.Ordinal).Trim();
        return new InstrumentId($"{leg1.Value}/{normalizedExpiry2}");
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