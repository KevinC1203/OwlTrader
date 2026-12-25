namespace QuantTrading.Charts.Tests;

using Microsoft.AspNetCore.Http;
using QuantTrading.Abstractions.RuntimeLogging;
using QuantTrading.Charts.Logging;

public sealed class RuntimeLogApiMapperTests
{
    [Fact]
    public void REQ_RuntimeLogApi_ParseQuery_MapsCategoryLevelSinceAndSearch()
    {
        var query = new QueryCollection(new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>
        {
            ["category"] = "api",
            ["level"] = "warn",
            ["sinceId"] = "42",
            ["limit"] = "100",
            ["q"] = "broker",
        });

        var options = RuntimeLogApiMapper.ParseQuery(query);
        Assert.Equal(RuntimeLogCategory.Api, options.Category);
        Assert.Equal(RuntimeLogLevel.Warn, options.MinLevel);
        Assert.Equal(42, options.SinceId);
        Assert.Equal(100, options.Limit);
        Assert.Equal("broker", options.SearchQuery);
    }

    [Fact]
    public void REQ_RuntimeLogApi_ToListResponse_ReturnsSerializedEntries()
    {
        var store = new RuntimeLogStore();
        store.Append(RuntimeLogCategory.System, RuntimeLogLevel.Info, "Host", "ok");
        var options = new RuntimeLogQueryOptions(Limit: 10);
        var response = RuntimeLogApiMapper.ToListResponse(store, options);
        var json = System.Text.Json.JsonSerializer.Serialize(response);
        Assert.Contains("\"category\":\"system\"", json, StringComparison.Ordinal);
        Assert.Contains("ok", json, StringComparison.Ordinal);
    }
}