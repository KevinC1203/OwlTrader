namespace QuantTrading.Charts.Tests;

using System.Net;
using System.Net.Http.Json;
using QuantTrading.Charts.Logging;

public sealed class ChartLoopbackHostLogsApiTests : IAsyncLifetime
{
    private ChartLoopbackHost? _host;
    private HttpClient? _client;

    public async Task InitializeAsync()
    {
        var repoRoot = FindRepoRoot();
        var dist = Path.Combine(repoRoot, "src", "QuantTrading.Desktop", "charts-host", "dist");
        if (!Directory.Exists(dist))
        {
            Directory.CreateDirectory(dist);
            await File.WriteAllTextAsync(Path.Combine(dist, "index.html"), "<!doctype html><title>test</title>");
        }

        _host = ChartHostFactory.Create(
            new QuantTrading.Application.TradingApplicationService(),
            repoRoot,
            dist);
        await _host.StartAsync();
        _client = new HttpClient { BaseAddress = _host.BaseUri };
        _host.RuntimeLogs.Append(
            QuantTrading.Abstractions.RuntimeLogging.RuntimeLogCategory.System,
            QuantTrading.Abstractions.RuntimeLogging.RuntimeLogLevel.Info,
            "Test",
            "seed");
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }
    }

    [Fact]
    public async Task REQ_ChartLoopbackHost_LogsApi_ReturnsEntriesAndClears()
    {
        Assert.NotNull(_client);
        var response = await _client.GetAsync("/api/logs?category=system&limit=50");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<LogsResponse>();
        Assert.NotNull(json);
        Assert.True(json!.Entries.Count >= 1);

        var clear = await _client.PostAsync("/api/logs/clear?category=system", null);
        Assert.Equal(HttpStatusCode.OK, clear.StatusCode);
        var after = await _client.GetFromJsonAsync<LogsResponse>("/api/logs?category=system&limit=50");
        Assert.NotNull(after);
        Assert.Empty(after!.Entries);
    }

    private sealed record LogsResponse(long LatestId, List<LogEntryDto> Entries);

    private sealed record LogEntryDto(long Id, string Message);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "QuantTrading.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException();
    }
}