using QuantTrading.Abstractions;
using QuantTrading.Adapters.Fubon;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonSymbolSpecMapperTests
{
    [Fact]
    public void REQ_SymbolBrokerSpec_AC04_MapTick_DerivesPriceScaleFromDecimalTick()
    {
        var (den, min) = FubonSymbolSpecMapper.MapTick(0.5m);
        Assert.Equal(2, den);
        Assert.Equal(1, min);
    }

    [Fact]
    public void REQ_SymbolBrokerSpec_AC05_ToSpecPatch_MergesTickerAndProduct()
    {
        var ticker = new FubonSymbolTickerSnapshot
        {
            Symbol = "TXFA7",
            ResolvedSymbol = "TXFA7",
            Name = "臺股期貨",
            Product = "TXF",
            ContractMonth = "202701",
            Exchange = "TAIFEX",
            AssetClass = FubonQuoteAssetClass.Future,
        };
        var product = new FubonProductSpecEntry
        {
            Product = "TXF",
            Name = "臺股期貨",
            ContractSize = 200,
            TickNum = 1,
            Currency = "TWD",
            AssetClass = FubonQuoteAssetClass.Future,
        };

        BrokerSymbolSpecPatch patch = FubonSymbolSpecMapper.ToSpecPatch(ticker, product);
        Assert.Equal("Futures", patch.AssetClass);
        Assert.Equal(200m, patch.BigPointValue);
        Assert.Equal(1, patch.MinMovement);
        Assert.Equal("TWD", patch.Currency);
    }
}