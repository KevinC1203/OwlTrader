namespace QuantTrading.Execution;

using QuantTrading.Domain;

public static class InstrumentAssetClassifier
{
    public static AssetClass Classify(InstrumentId instrumentId)
    {
        var value = instrumentId.Value.Trim();
        if (value.Length == 0)
        {
            return AssetClass.Unknown;
        }

        if (value.All(char.IsAsciiDigit))
        {
            return AssetClass.Stock;
        }

        var product = value;
        var dash = value.IndexOf('-', StringComparison.Ordinal);
        if (dash > 0)
        {
            product = value[..dash];
        }

        if (product.StartsWith("TXO", StringComparison.OrdinalIgnoreCase)
            || product.StartsWith("TEO", StringComparison.OrdinalIgnoreCase)
            || product.StartsWith("TGO", StringComparison.OrdinalIgnoreCase))
        {
            return AssetClass.Option;
        }

        return AssetClass.Future;
    }
}