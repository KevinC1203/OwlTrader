namespace QuantTrading.TradingCalendar;

using QuantTrading.Abstractions;

public static class BrokerSymbolSpecTaifexSupplement
{
    public static BrokerSymbolSpecPatch Apply(
        BrokerSymbolSpecPatch patch,
        TaifexProductSpecSnapshot? taifex,
        bool omitDisplayName = false)
    {
        if (taifex is null)
        {
            return omitDisplayName ? WithoutDisplayName(patch) : patch;
        }

        int? priceScale = patch.PriceScaleDenominator;
        int? minMovement = patch.MinMovement;
        if (ShouldSupplementTick(patch, taifex.PrimaryTick))
        {
            (priceScale, minMovement) = MapTick(taifex.PrimaryTick!.Value);
        }

        return new BrokerSymbolSpecPatch
        {
            DisplayName = omitDisplayName ? null : patch.DisplayName ?? taifex.Name,
            Description = patch.Description,
            AssetClass = patch.AssetClass,
            Exchange = patch.Exchange ?? "TAIFEX",
            PriceScaleDenominator = priceScale,
            MinMovement = minMovement,
            BigPointValue = patch.BigPointValue ?? taifex.Multiplier,
            Currency = patch.Currency ?? taifex.Currency,
            SettlementOrExpiry = patch.SettlementOrExpiry,
        };
    }

    public static BrokerSymbolSpecPatch WithoutDisplayName(BrokerSymbolSpecPatch patch) =>
        new()
        {
            DisplayName = null,
            Description = patch.Description,
            AssetClass = patch.AssetClass,
            Exchange = patch.Exchange,
            PriceScaleDenominator = patch.PriceScaleDenominator,
            MinMovement = patch.MinMovement,
            BigPointValue = patch.BigPointValue,
            Currency = patch.Currency,
            SettlementOrExpiry = patch.SettlementOrExpiry,
        };

    private static bool ShouldSupplementTick(BrokerSymbolSpecPatch patch, decimal? taifexTick)
    {
        if (taifexTick is null or <= 0)
        {
            return false;
        }

        if (patch.PriceScaleDenominator is null or <= 0 || patch.MinMovement is null or <= 0)
        {
            return true;
        }

        var isDefaultUnity = patch.PriceScaleDenominator == 1 && patch.MinMovement == 1;
        return isDefaultUnity && taifexTick != 1m;
    }

    public static (int Denominator, int MinMovement) MapTick(decimal tick) =>
        TaifexTickEncoding.FromDecimalTick(tick);
}