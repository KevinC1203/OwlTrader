using QuantTrading.Application;
using QuantTrading.Charts.Settings;

namespace QuantTrading.Charts.Tests;

public sealed class SymbolMappingOrderRoutingTests
{
    [Fact]
    public void REQ002_SymbolMapping_ManualOverridesAutoResolution()
    {
        using var env = new TestMappingEnv();
        env.Store.ReplaceMappingsForClient(
            "fubon-1",
            [new SymbolMappingRow { ChartSymbol = "TX", Mode = "manual", OrderSymbol = "TXFC8" }]);

        var manual = env.Store.TryGetManualOrderSymbol("fubon-1", "TX");
        Assert.Equal("TXFC8", manual);

        var resolved = SymbolSettingsExecutionHelper.TryResolveExecutableInstrumentIdWithBrokerMapping(
            env.Store,
            "fubon-1",
            store: null,
            "TX",
            DateTimeOffset.UtcNow);
        Assert.Equal("TXFC8", resolved);
    }

    [Fact]
    public void REQ002_SymbolMapping_AutoMode_FallsBackWhenNoManualRow()
    {
        using var env = new TestMappingEnv();
        env.Store.ReplaceMappingsForClient(
            "fubon-1",
            [new SymbolMappingRow { ChartSymbol = "TX", Mode = "auto", OrderSymbol = null }]);

        Assert.Null(env.Store.TryGetManualOrderSymbol("fubon-1", "TX"));
    }

    [Fact]
    public void REQ002_SymbolMapping_ImportExportRoundTrip()
    {
        using var env = new TestMappingEnv();
        var rows = new List<SymbolMappingRow>
        {
            new() { ChartSymbol = "MTX", Mode = "manual", OrderSymbol = "MTXFC7" },
            new() { ChartSymbol = "TX", Mode = "auto", OrderSymbol = null },
        };
        env.Store.ReplaceMappingsForClient("paper-1", rows);

        var export = SymbolMappingStore.ExportForClient(env.Store.Snapshot(), "paper-1");
        env.Store.ClearMappingsForClient("paper-1");
        Assert.Empty(env.Store.GetMappingsForClient("paper-1"));

        env.Store.ImportForClient("paper-1", export);
        var roundTrip = env.Store.GetMappingsForClient("paper-1");
        Assert.Equal(2, roundTrip.Count);
        Assert.Equal("MTXFC7", roundTrip[0].OrderSymbol);
    }

    private sealed class TestMappingEnv : IDisposable
    {
        public TestMappingEnv()
        {
            var root = Path.Combine(Path.GetTempPath(), $"owl-map-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            Layout = new DesktopConfigLayout(root, RepoLayout.FindRepositoryRoot());
            Store = new SymbolMappingStore(Layout);
        }

        public DesktopConfigLayout Layout { get; }

        public SymbolMappingStore Store { get; }

        public void Dispose() => Directory.Delete(Layout.RootDirectory, recursive: true);
    }
}