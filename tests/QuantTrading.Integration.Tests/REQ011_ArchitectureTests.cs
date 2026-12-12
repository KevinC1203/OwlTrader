namespace QuantTrading.Integration.Tests;

public sealed class Req011ArchitectureTests
{
    [Fact]
    public void REQ011_AC04_core_does_not_reference_adapters()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var coreProject = Path.Combine(repoRoot, "src", "QuantTrading.Core", "QuantTrading.Core.csproj");
        var text = File.ReadAllText(coreProject);
        Assert.DoesNotContain("QuantTrading.Adapters", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void REQ011_AC04_example_adapter_project_exists()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var exampleProject = Path.Combine(repoRoot, "src", "QuantTrading.Adapters.Example", "QuantTrading.Adapters.Example.csproj");
        Assert.True(File.Exists(exampleProject));
    }
}