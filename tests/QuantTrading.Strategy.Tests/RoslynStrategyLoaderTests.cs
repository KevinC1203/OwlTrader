namespace QuantTrading.Strategy.Tests;

using QuantTrading.Strategy.Roslyn;

public sealed class RoslynStrategyLoaderTests
{
    [Fact]
    public void REQ_RoslynLoader_ValidScript_CompilesAndDiscoversStrategy()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"owl-roslyn-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var loader = new RoslynStrategyLoader(dir);
        var source = """
            using QuantTrading.Strategy;
            [Strategy("demo", "Demo")] 
            public sealed class DemoStrategy : StrategyBase {
              protected override void OnBarUpdate() { }
            }
            """;
        var result = loader.CompileSource("DemoStrategy.cs", source);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.Single(result.Types);
        Assert.Equal("demo", result.Types[0].StrategyId);
    }

    [Fact]
    public void REQ_RoslynLoader_InvalidScript_ReturnsDiagnostics()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"owl-roslyn-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var loader = new RoslynStrategyLoader(dir);
        var result = loader.CompileSource("Bad.cs", "class {{{");
        Assert.False(result.Success);
        Assert.NotEmpty(result.Diagnostics);
    }
}