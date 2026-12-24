namespace QuantTrading.Charts.Tests;

using QuantTrading.Strategy;

public sealed class ChartStrategyScriptReadTests
{
    [Fact]
    public void REQ_ChartStrategyScript_ReadEndpointReturnsSavedSource()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"owl-scripts-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "ProbeStrategy.cs");
            const string source = "// probe strategy";
            File.WriteAllText(file, source);
            var catalog = new StrategyCatalog(new QuantTrading.Strategy.Roslyn.RoslynStrategyLoader(dir));
            var service = new ChartStrategyScriptService(dir, catalog);
            var payload = service.ReadScript("ProbeStrategy.cs");
            var json = System.Text.Json.JsonSerializer.Serialize(payload);
            Assert.Contains(source, json, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}