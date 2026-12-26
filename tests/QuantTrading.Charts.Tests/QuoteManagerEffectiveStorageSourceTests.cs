namespace QuantTrading.Charts.Tests;

using QuantTrading.Charts.Settings;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.Domain;

public class QuoteManagerEffectiveStorageSourceTests
{
    [Fact]
    public void REQ_QuoteManager_AC18_ResolveEffectiveStorageSourceId_matches_primary_mapping_slot()
    {
        var mapping = TaiwanFuturesSourceMappingDefaults.ResolveForSymbol("MTX", null);
        var def = new SymbolDefinition
        {
            Symbol = "MTX",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 50,
            Currency = "TWD",
            IsBuiltIn = true,
        };
        Assert.Equal(
            CatalogDataSourceIds.Taifex,
            QuoteManagerEffectiveSource.ResolveEffectiveStorageSourceId(def, mapping));
    }

    [Fact]
    public void REQ_QuoteManager_AC18_explicit_storage_source_id_wins_over_mapping()
    {
        var mapping = TaiwanFuturesSourceMappingDefaults.ResolveForSymbol("MXFA7", null);
        var def = new SymbolDefinition
        {
            Symbol = "MXFA7",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 50,
            Currency = "TWD",
            StorageSourceId = CatalogDataSourceIds.Fubon,
        };
        Assert.Equal(
            CatalogDataSourceIds.Fubon,
            QuoteManagerEffectiveSource.ResolveEffectiveStorageSourceId(def, mapping));
    }
}