namespace QuantTrading.Charts.Tests;

public sealed class ChartStrategyLiveExecutionFingerprintTests
{
    [Fact]
    public void REQ_ChartLiveSync_OnlySelectionChanged_DoesNotRestartRunners()
    {
        var previous = SampleList(selected: "a");
        var incoming = SampleList(selected: "b");
        Assert.True(ChartStrategyLiveExecutionFingerprint.OnlySelectionChanged(previous, incoming));
    }

    [Fact]
    public void REQ_ChartLiveSync_ParameterChange_IsNotSelectionOnly()
    {
        var previous = SampleList(selected: "a");
        var incoming = SampleList(selected: "a");
        incoming.Entries[0].StrategyParameters["fast"] = "10";
        Assert.False(ChartStrategyLiveExecutionFingerprint.OnlySelectionChanged(previous, incoming));
    }

    private static ChartStrategyListDocument SampleList(string selected)
    {
        var entry = ChartStrategyService.CreateDefaultEntry("TX");
        entry.Id = "a";
        entry.StrategyParameters["fast"] = "5";
        return new ChartStrategyListDocument
        {
            Version = 1,
            SelectedEntryId = selected,
            Entries = [entry],
        };
    }
}