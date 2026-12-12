namespace QuantTrading.Risk.Tests;

public sealed class RiskLimitsFileTests
{
    [Fact]
    public void REQ004_LoadPaperExample_produces_risk_limits()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "docs", "config", "risk.limits.paper.example.json"));
        var doc = RiskLimitsFile.LoadRequired(path);
        var limits = doc.ToRiskLimits();
        Assert.Equal(5, limits.MaxNetPosition);
        Assert.Equal(30, limits.StaleQuoteSecondsDay);
        Assert.False(limits.KillSwitchAutoFlatten);
    }
}