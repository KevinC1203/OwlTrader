namespace QuantTrading.Adapters.Fubon;

using QuantTrading.Domain;

public static class FubonNeoInstrumentCodec
{
    public static InstrumentId FromBrokerSymbol(string symbol, string expiryDate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);
        ArgumentException.ThrowIfNullOrWhiteSpace(expiryDate);
        var normalized = expiryDate.Replace("/", string.Empty, StringComparison.Ordinal).Trim();
        return new InstrumentId($"{symbol.Trim()}-{normalized}");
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