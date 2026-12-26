namespace QuantTrading.Charts.Tests;

using QuantTrading.Charts.Settings;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class CanonicalSymbolMappingTests
{
    [Fact]
    public void REQ_SourceMapping_AC01_StoreRoundTrip_PersistsInCustomJson()
    {
        var root = RepoRoot();
        var temp = Path.Combine(Path.GetTempPath(), $"owl-map-{Guid.NewGuid():N}.json");
        var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
        var instruments = Path.Combine(root, "config", "instruments.taifex.json");
        var store = new SymbolSettingsStore(root, instruments, holidays, null, temp);

        var mapping = new SymbolSourceMapping
        {
            ExternalCodes =
            [
                new SymbolExternalCode { SourceId = "taifex", Code = "MTX" },
                new SymbolExternalCode { SourceId = "fubon", Code = "MXF" },
            ],
            DataSources =
            [
                new SymbolDataSourceEntry { Priority = 1, SourceType = SymbolDataSourceType.LocalTaifexRpt, SymbolCode = "MTX" },
                new SymbolDataSourceEntry { Priority = 2, SourceType = SymbolDataSourceType.BrokerFubon, SymbolCode = "MXF" },
            ],
            ExecutionMappings =
            [
                new SymbolExecutionMapping { AdapterId = "fubon", SymbolCode = "MXF", Exchange = "TAIFEX" },
            ],
        };

        store.SaveSourceMapping("MTX", mapping);
        store.Reload();

        Assert.NotNull(store.TryGetStoredSourceMapping("MTX"));
        var mapper = store.CreateCanonicalMapper();
        Assert.True(mapper.TryResolveCanonical("fubon", "MXF", out var canonical));
        Assert.Equal("MTX", canonical);
        Assert.True(mapper.TryResolveExternal("MTX", "fubon", out var external));
        Assert.Equal("MXF", external);
        Assert.Equal("MXF", mapper.TryResolveExecutionSymbol("MTX", "fubon"));

        File.Delete(temp);
    }

    [Fact]
    public void REQ_SourceMapping_AC02_TaiwanDefaults_MtxToMxf_TxToTxf()
    {
        var root = RepoRoot();
        var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
        var instruments = Path.Combine(root, "config", "instruments.taifex.json");
        var store = new SymbolSettingsStore(root, instruments, holidays);

        var mapper = store.CreateCanonicalMapper();
        Assert.True(mapper.TryResolveCanonical("fubon", "MXF", out var mtx));
        Assert.Equal("MTX", mtx);
        Assert.True(mapper.TryResolveCanonical("taifex", "TX", out var tx));
        Assert.Equal("TX", tx);
        Assert.True(mapper.TryResolveExternal("TX", "fubon", out var txf));
        Assert.Equal("TXF", txf);
    }

    [Fact]
    public void REQ_SourceMapping_AC03_BackwardCompat_CustomSymbolsWithoutMappings()
    {
        var root = RepoRoot();
        var temp = Path.Combine(Path.GetTempPath(), $"owl-map-{Guid.NewGuid():N}.json");
        File.WriteAllText(
            temp,
            """
            {
              "Version": "1",
              "Symbols": [
                {
                  "Symbol": "ZZZ",
                  "Exchange": "TAIFEX",
                  "PriceScaleDenominator": 1,
                  "MinMovement": 1,
                  "BigPointValue": 50,
                  "Currency": "TWD"
                }
              ]
            }
            """);
        var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
        var instruments = Path.Combine(root, "config", "instruments.taifex.json");
        var store = new SymbolSettingsStore(root, instruments, holidays, null, temp);
        var mapping = store.GetEffectiveSourceMapping("ZZZ");
        Assert.Single(mapping.DataSources);
        Assert.Equal("custom", mapping.ExternalCodes[0].SourceId);
        Assert.Equal("ZZZ", mapping.ExternalCodes[0].Code);
        File.Delete(temp);
    }

    [Fact]
    public void REQ_SourceMapping_AC04_ApplyPreset_StoresOverride()
    {
        var root = RepoRoot();
        var temp = Path.Combine(Path.GetTempPath(), $"owl-map-{Guid.NewGuid():N}.json");
        var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
        var instruments = Path.Combine(root, "config", "instruments.taifex.json");
        var store = new SymbolSettingsStore(root, instruments, holidays, null, temp);

        var preset = store.ApplyTaiwanFuturesPreset("MTX");
        Assert.Contains(preset.ExternalCodes, e => e.Code == "MXF");
        Assert.NotNull(store.TryGetStoredSourceMapping("MTX"));
        File.Delete(temp);
    }

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}