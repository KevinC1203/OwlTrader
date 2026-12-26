namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Charts.Settings;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class BarStorageInstrumentResolverTests
{
    [Fact]
    public void REQ_SymbolParity_AC05_RootSource_IncludesDirectAndMonthlyBrokerId()
    {
        var mapping = TaiwanFuturesSourceMappingDefaults.ResolveForSymbol("MTX", null);
        var source = mapping.DataSources.First(d => d.SourceType == SymbolDataSourceType.LocalTaifexRpt);
        var candidates = BarStorageInstrumentResolver.GetReadCandidates(
            "MTX",
            null,
            source,
            mapping,
            segmentExpiryYyyyMm: "202701",
            asOfUtc: DateTimeOffset.UtcNow,
            resolveFrontMonthOutright: null);

        Assert.Contains("MTX", candidates, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("MTX-202701", candidates, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("MXFA7", candidates, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void REQ_QuoteManager_AC04_FubonSource_IncludesBrokerMonthCode()
    {
        var mapping = TaiwanFuturesSourceMappingDefaults.ResolveForSymbol("MTX", null);
        var source = mapping.DataSources.First(d => d.SourceType == SymbolDataSourceType.BrokerFubon);
        var candidates = BarStorageInstrumentResolver.GetReadCandidates(
            "MTX",
            null,
            source,
            mapping,
            segmentExpiryYyyyMm: "202701",
            asOfUtc: DateTimeOffset.UtcNow,
            resolveFrontMonthOutright: null);

        Assert.Contains("MXF", candidates, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("MXFA7", candidates, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void REQ_SymbolParity_AC06_ContinuousSegment_MergesUnderContinuousRoot()
    {
        var continuous = new SymbolDefinition
        {
            Symbol = "MTX_CONT",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 50,
            Currency = "TWD",
            IsContinuous = true,
            ContinuousConfig = new ContinuousFuturesConfig
            {
                RootSymbol = "MTX",
                ContractMonths = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12],
                ContractCodePrefix = "MXF",
                RolloverRuleType = CustomRolloverRuleKind.DaysBeforeExpiry,
                RolloverTime = new TimeOnly(13, 30),
            },
        };

        Assert.True(
            BarStorageInstrumentResolver.IsInstrumentUnderContinuousRoot("MXFA7", "MTX", continuous));
        Assert.False(
            BarStorageInstrumentResolver.IsInstrumentUnderContinuousRoot("TXFA7", "MTX", continuous));
    }
}