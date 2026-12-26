namespace QuantTrading.Charts.Tests;

using QuantTrading.Charts.Settings;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.Domain;

public class QuoteManagerSingleSourceTests
{
    [Fact]
    public void REQ_QuoteManager_AC04_legacy_dual_source_mapping_collapses_to_primary()
    {
        var legacy = new SymbolSourceMapping
        {
            DataSources =
            [
                new SymbolDataSourceEntry
                {
                    Priority = 1,
                    SourceType = SymbolDataSourceType.LocalTaifexRpt,
                    SymbolCode = "TX-202701",
                    Enabled = true,
                },
                new SymbolDataSourceEntry
                {
                    Priority = 2,
                    SourceType = SymbolDataSourceType.BrokerFubon,
                    SymbolCode = "TXFA7",
                    Enabled = true,
                },
            ],
        };

        var single = QuoteManagerEffectiveSource.ToSingleSourceMapping(null, legacy);
        Assert.Single(single.DataSources);
        Assert.Equal("TX-202701", single.DataSources[0].SymbolCode);
        Assert.Equal(CatalogDataSourceIds.Taifex, QuoteManagerEffectiveSource.ResolveStorageSourceId(null, single));
    }

    [Fact]
    public void REQ_QuoteManager_AC05_dictionary_inheritance_applies_specs()
    {
        var dict = new SymbolDictionaryEntry
        {
            SymbolRoot = "MTX",
            BigPointValue = 50,
            PriceScaleDenominator = 1,
            MinMovement = 1,
            Exchange = "TAIFEX",
            Currency = "TWD",
        };
        var symbol = new SymbolDefinition
        {
            Symbol = "MTX-202703",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 0,
            Currency = "TWD",
            SymbolRoot = "MTX",
        };

        var enriched = QuoteManagerEffectiveSource.ApplyDictionaryAndRoot(symbol, dict);
        Assert.Equal(50m, enriched.BigPointValue);
    }
}