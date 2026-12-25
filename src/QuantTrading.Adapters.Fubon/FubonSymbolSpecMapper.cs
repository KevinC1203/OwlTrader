namespace QuantTrading.Adapters.Fubon;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public static class FubonSymbolSpecMapper
{
    public static BrokerSymbolSpecPatch ToSpecPatch(
        FubonSymbolTickerSnapshot ticker,
        FubonProductSpecEntry? product)
    {
        var tick = ticker.TickNum ?? product?.TickNum;
        var (denominator, minMovement) = MapTick(tick);
        var contractSize = ticker.ContractSize ?? product?.ContractSize;
        return new BrokerSymbolSpecPatch
        {
            DisplayName = ticker.Name ?? product?.Name,
            Description = BuildDescription(ticker, product),
            AssetClass = MapAssetClass(ticker.AssetClass),
            Exchange = (ticker.Exchange ?? product?.Exchange ?? "TAIFEX").ToUpperInvariant(),
            PriceScaleDenominator = denominator,
            MinMovement = minMovement,
            BigPointValue = contractSize,
            Currency = (ticker.Currency ?? product?.Currency ?? "TWD").ToUpperInvariant(),
            SettlementOrExpiry = ticker.EndDate ?? ticker.ContractMonth,
        };
    }

    public static BrokerSymbolSpecPatch ToSpecPatch(FubonProductSpecEntry product)
    {
        var (denominator, minMovement) = MapTick(product.TickNum);
        return new BrokerSymbolSpecPatch
        {
            DisplayName = product.Name,
            Description = product.UnderlyingSymbol is { Length: > 0 } underlying
                ? $"標的 {underlying}"
                : null,
            AssetClass = MapAssetClass(product.AssetClass),
            Exchange = (product.Exchange ?? "TAIFEX").ToUpperInvariant(),
            PriceScaleDenominator = denominator,
            MinMovement = minMovement,
            BigPointValue = product.ContractSize,
            Currency = (product.Currency ?? "TWD").ToUpperInvariant(),
        };
    }

    public static BrokerSymbolSearchHit ToSearchHit(FubonDirectoryEntry entry) =>
        new(
            entry.InstrumentId,
            entry.Name,
            entry.Exchange ?? (entry.AssetClass == FubonQuoteAssetClass.Stock ? "TWSE" : "TAIFEX"),
            MapAssetClass(entry.AssetClass),
            entry.InstrumentId,
            "FubonNeo");

    public static BrokerSymbolSearchHit ToSearchHit(FubonProductSpecEntry product) =>
        new(
            product.Product,
            product.Name,
            product.Exchange ?? "TAIFEX",
            MapAssetClass(product.AssetClass),
            product.Product,
            "FubonNeo");

    private static string MapAssetClass(FubonQuoteAssetClass assetClass) =>
        assetClass switch
        {
            FubonQuoteAssetClass.Stock => nameof(SymbolAssetClass.Stock),
            FubonQuoteAssetClass.Option => nameof(SymbolAssetClass.Option),
            _ => nameof(SymbolAssetClass.Futures),
        };

    private static string? BuildDescription(FubonSymbolTickerSnapshot ticker, FubonProductSpecEntry? product)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(ticker.Product))
        {
            parts.Add($"商品 {ticker.Product}");
        }

        if (!string.IsNullOrWhiteSpace(ticker.ContractMonth))
        {
            parts.Add($"月份 {ticker.ContractMonth}");
        }

        if (product?.UnderlyingSymbol is { Length: > 0 } underlying)
        {
            parts.Add($"標的 {underlying}");
        }

        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    public static (int Denominator, int MinMovement) MapTick(decimal? tick)
    {
        if (tick is null or <= 0)
        {
            return (1, 1);
        }

        var value = tick.Value;
        var bestDenominator = 1;
        var bestMinMovement = (int)Math.Max(1, Math.Round(value, MidpointRounding.AwayFromZero));
        for (var denominator = 1; denominator <= 10_000; denominator++)
        {
            var scaled = value * denominator;
            var rounded = Math.Round(scaled, MidpointRounding.AwayFromZero);
            if (Math.Abs(scaled - rounded) >= 0.0000001m)
            {
                continue;
            }

            var minMovement = (int)rounded;
            if (minMovement <= 0)
            {
                continue;
            }

            if (denominator < bestDenominator || bestDenominator == 1 && minMovement > 0)
            {
                bestDenominator = denominator;
                bestMinMovement = minMovement;
            }

            break;
        }

        return (bestDenominator, bestMinMovement);
    }
}