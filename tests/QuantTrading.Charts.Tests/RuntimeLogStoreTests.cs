namespace QuantTrading.Charts.Tests;

using QuantTrading.Abstractions.RuntimeLogging;
using QuantTrading.Charts.Logging;

public sealed class RuntimeLogStoreTests
{
    [Fact]
    public void REQ_RuntimeLogStore_RingBuffer_EvictsOldestWhenOverCapacity()
    {
        var store = new RuntimeLogStore(capacity: 100);
        for (var i = 0; i < 150; i++)
        {
            store.Append(RuntimeLogCategory.System, RuntimeLogLevel.Info, "Test", $"Message {i}");
        }

        var ids = store.Query(new RuntimeLogQueryOptions(Limit: 500)).Select(e => e.Id).ToList();
        Assert.Equal(100, ids.Count);
        Assert.Equal(51, ids[0]);
        Assert.Equal(150, ids[^1]);
    }

    [Fact]
    public void REQ_RuntimeLogStore_SinceId_ReturnsOnlyNewerEntries()
    {
        var store = new RuntimeLogStore();
        store.Append(RuntimeLogCategory.Api, RuntimeLogLevel.Info, "A", "one");
        store.Append(RuntimeLogCategory.Api, RuntimeLogLevel.Info, "A", "two");
        var third = store.Append(RuntimeLogCategory.Api, RuntimeLogLevel.Info, "A", "three");

        var incremental = store.Query(new RuntimeLogQueryOptions(SinceId: third.Id - 1, Limit: 10));
        Assert.Single(incremental);
        Assert.Equal("three", incremental[0].Message);
    }

    [Fact]
    public void REQ_RuntimeLogStore_FiltersCategoryLevelAndSearch()
    {
        var store = new RuntimeLogStore();
        store.Append(RuntimeLogCategory.System, RuntimeLogLevel.Info, "Host", "started");
        store.Append(RuntimeLogCategory.Api, RuntimeLogLevel.Warn, "Broker", "rate limit");
        store.Append(RuntimeLogCategory.Strategy, RuntimeLogLevel.Error, "Live", "compilation failed");

        var apiOnly = store.Query(new RuntimeLogQueryOptions(Category: RuntimeLogCategory.Api, Limit: 50));
        Assert.Single(apiOnly);

        var errors = store.Query(new RuntimeLogQueryOptions(MinLevel: RuntimeLogLevel.Error, Limit: 50));
        Assert.Single(errors);

        var search = store.Query(new RuntimeLogQueryOptions(SearchQuery: "compil", Limit: 50));
        Assert.Single(search);
    }

    [Fact]
    public void REQ_RuntimeLogStore_Clear_RemovesAllOrOneCategory()
    {
        var store = new RuntimeLogStore();
        store.Append(RuntimeLogCategory.System, RuntimeLogLevel.Info, "A", "s");
        store.Append(RuntimeLogCategory.Api, RuntimeLogLevel.Info, "B", "a");

        store.Clear(RuntimeLogCategory.Api);
        Assert.Single(store.Query(new RuntimeLogQueryOptions(Limit: 50)));

        store.Clear();
        Assert.Empty(store.Query(new RuntimeLogQueryOptions(Limit: 50)));
    }

    [Fact]
    public void REQ_RuntimeLogStore_RedactsSensitiveFields()
    {
        var store = new RuntimeLogStore();
        var entry = store.Append(
            RuntimeLogCategory.Api,
            RuntimeLogLevel.Info,
            "Login",
            "password=abc123 api_key=secretvalue",
            new { password = "pw", apiKey = "key", note = "ok" });

        Assert.DoesNotContain("abc123", entry.Message, StringComparison.Ordinal);
        Assert.Contains("***", entry.Message, StringComparison.Ordinal);
        Assert.NotNull(entry.Detail);
        var detailText = entry.Detail!.ToString() ?? string.Empty;
        Assert.Contains("***", detailText, StringComparison.Ordinal);
        Assert.Contains("ok", detailText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task REQ_RuntimeLogStore_ThreadSafeAppends()
    {
        var store = new RuntimeLogStore(capacity: 5000);
        await Parallel.ForEachAsync(
            Enumerable.Range(0, 200),
            async (i, _) =>
            {
                await Task.Yield();
                store.Append(RuntimeLogCategory.System, RuntimeLogLevel.Info, "Worker", $"m{i}");
            });

        Assert.Equal(200, store.LatestId);
        Assert.Equal(200, store.Query(new RuntimeLogQueryOptions(Limit: 5000)).Count);
    }
}