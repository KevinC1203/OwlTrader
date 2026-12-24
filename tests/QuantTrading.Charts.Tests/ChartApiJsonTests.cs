using System.Text.Json;
using QuantTrading.Charts;

namespace QuantTrading.Charts.Tests;

public sealed class ChartApiJsonTests
{
    [Fact]
    public void REQ005_ChartApiJson_SerializesTradePointKindAsCamelCaseString()
    {
        var point = new ChartTradePointDto(
            ChartTradePointKind.LongEntry,
            TimeUtcSeconds: 1_735_689_600,
            Price: 20000m,
            Quantity: 1m,
            Label: "多 20000",
            Source: "backtest");

        var json = JsonSerializer.Serialize(point, ChartApiJson.Options);
        using var doc = JsonDocument.Parse(json);

        Assert.Equal(JsonValueKind.String, doc.RootElement.GetProperty("kind").ValueKind);
        Assert.Equal("longEntry", doc.RootElement.GetProperty("kind").GetString());
    }

    [Fact]
    public void REQ_ChartApiJson_PreservesStrategyParameterDictionaryKeyCasing()
    {
        var payload = new
        {
            strategyParameters = new Dictionary<string, string>
            {
                ["FastLength"] = "5",
                ["SlowLength"] = "15",
            },
        };

        var json = JsonSerializer.Serialize(payload, ChartApiJson.Options);
        using var doc = JsonDocument.Parse(json);
        var keys = doc.RootElement.GetProperty("strategyParameters").EnumerateObject().Select(p => p.Name).ToList();
        Assert.Contains("FastLength", keys);
        Assert.Contains("SlowLength", keys);
        Assert.DoesNotContain("fastLength", keys);
    }
}