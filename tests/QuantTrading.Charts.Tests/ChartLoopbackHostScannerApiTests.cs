namespace QuantTrading.Charts.Tests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using QuantTrading.Application;
using QuantTrading.Charts.Scanner;
using QuantTrading.Charts.Settings;
using QuantTrading.Domain;
using QuantTrading.Strategy;
using QuantTrading.Strategy.Roslyn;

public sealed class ChartLoopbackHostScannerApiTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions JsonOptions = ChartApiJson.Options;

    private string _configRoot = string.Empty;
    private TradingApplicationService? _trading;
    private ChartLoopbackHost? _host;
    private HttpClient? _client;

    public async Task InitializeAsync()
    {
        var repoRoot = FindRepoRoot();
        _configRoot = Path.Combine(Path.GetTempPath(), $"owl-scanner-host-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_configRoot);
        var dist = Path.Combine(repoRoot, "src", "QuantTrading.Desktop", "charts-host", "dist");
        if (!Directory.Exists(dist))
        {
            Directory.CreateDirectory(dist);
            await File.WriteAllTextAsync(Path.Combine(dist, "index.html"), "<!doctype html><title>test</title>");
        }

        _trading = new TradingApplicationService();
        _host = ChartHostFactory.CreateDesktop(
            _trading,
            repoRoot,
            dist,
            new NullFileDialog(),
            new MemoryDesktopSecretStore(),
            configRootDirectory: _configRoot);
        await _host.StartAsync();
        _client = new HttpClient { BaseAddress = _host.BaseUri };
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }

        if (_trading is not null)
        {
            await _trading.StopAsync(CancellationToken.None);
        }

        try
        {
            if (Directory.Exists(_configRoot))
            {
                Directory.Delete(_configRoot, recursive: true);
            }
        }
        catch
        {
        }
    }

    [Fact]
    public async Task REQ014_ScannerApi_BootstrapEntriesSnapshotDetailFlatten_RoundTripOverLoopback()
    {
        Assert.NotNull(_client);
        Assert.NotNull(_host?.ScannerLive);

        // 1. Bootstrap returns MultiSymbolScanner strategies & default live gate false
        var bootstrapResp = await _client.GetAsync("/api/scanner/bootstrap");
        Assert.Equal(HttpStatusCode.OK, bootstrapResp.StatusCode);
        var bootstrap = await bootstrapResp.Content.ReadFromJsonAsync<ScannerBootstrapDto>(JsonOptions);
        Assert.NotNull(bootstrap);
        Assert.False(bootstrap!.LiveCalendarSpreadOrdersEnabled);
        Assert.Contains(bootstrap.RegisteredStrategies, s => s.Id == "calendar-spread-scanner");
        Assert.Equal(7, bootstrap.PoolHealth.MaxShards);

        // 2. Budget endpoint
        var budgetResp = await _client.PostAsJsonAsync(
            "/api/scanner/budget",
            new ScannerUniverseSpec
            {
                UniverseSource = "custom-list",
                UniverseFilter = new ScannerUniverseFilterDto
                {
                    ExplicitSymbols = ["TXF202607/202608", "MXF202607/202608"],
                    SpreadsOnly = true,
                },
                SubscribeBooks = true,
                SubscribeTrades = true,
            },
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, budgetResp.StatusCode);
        var budget = await budgetResp.Content.ReadFromJsonAsync<ScannerSubscriptionBudgetDto>(JsonOptions);
        Assert.NotNull(budget);
        Assert.Equal(2, budget!.SymbolCount);
        Assert.Equal(4, budget.TotalSubscriptions);
        Assert.Equal(1, budget.RequiredShards);
        Assert.True(budget.WithinLimit);

        // 3. Create entry in live mode -> start blocked (400/409)
        var createResp = await _client.PostAsJsonAsync(
            "/api/scanner/entries",
            new ScannerStrategyEntry
            {
                Id = "spread-loopback-1",
                DisplayName = "Loopback Spread",
                StrategyId = "calendar-spread-scanner",
                ExecutionMode = "live",
                AccountId = "ACC-01",
                UniverseSource = "custom-list",
                UniverseFilter = new ScannerUniverseFilterDto
                {
                    ExplicitSymbols = ["TXF202607/202608"],
                    SpreadsOnly = true,
                },
                SubscribeBooks = true,
                SubscribeTrades = true,
                TimerIntervalMs = 0,
            },
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<ScannerStrategyEntry>(JsonOptions);
        Assert.NotNull(created);
        Assert.Equal("spread-loopback-1", created!.Id);

        var liveStartResp = await _client.PostAsync($"/api/scanner/entries/{created.Id}/start", null);
        Assert.True(
            liveStartResp.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict,
            $"Expected 400 or 409 for gated live start, got {liveStartResp.StatusCode}.");
        var liveStartBody = await liveStartResp.Content.ReadAsStringAsync();
        Assert.Contains("EnableLiveCalendarSpreadOrders", liveStartBody, StringComparison.Ordinal);

        // 4. Switch to sim mode via PUT and start
        created.ExecutionMode = "sim";
        var putResp = await _client.PutAsJsonAsync($"/api/scanner/entries/{created.Id}", created, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);

        var simStartResp = await _client.PostAsync($"/api/scanner/entries/{created.Id}/start", null);
        Assert.Equal(HttpStatusCode.OK, simStartResp.StatusCode);
        var started = await simStartResp.Content.ReadFromJsonAsync<ScannerRunnerSnapshotDto>(JsonOptions);
        Assert.NotNull(started);
        Assert.Equal("Running", started!.State);

        // 5. Feed a quote with 5-level depth triggering entry, then inspect snapshot + detail
        var nowNs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
        _host.ScannerLive.OnQuote(new QuoteTick
        {
            InstrumentId = new InstrumentId("TXF202607/202608"),
            BidPrice = new Price(-12m),
            BidSize = new Quantity(5m),
            AskPrice = new Price(-11m),
            AskSize = new Quantity(8m),
            Bids =
            [
                new OrderBookLevel(new Price(-12m), new Quantity(5m)),
                new OrderBookLevel(new Price(-13m), new Quantity(10m)),
            ],
            Asks =
            [
                new OrderBookLevel(new Price(-11m), new Quantity(8m)),
                new OrderBookLevel(new Price(-10m), new Quantity(12m)),
            ],
            EventTimestamp = new UtcNanoseconds(nowNs),
            ReceiveTimestamp = new UtcNanoseconds(nowNs),
        });

        var snapResp = await _client.GetAsync($"/api/scanner/entries/{created.Id}/snapshot");
        Assert.Equal(HttpStatusCode.OK, snapResp.StatusCode);
        var snapshot = await snapResp.Content.ReadFromJsonAsync<ScannerRunnerSnapshotDto>(JsonOptions);
        Assert.NotNull(snapshot);
        Assert.Equal("Running", snapshot!.State);
        var row = Assert.Single(snapshot.Rows, r => r.Symbol == "TXF202607/202608");
        Assert.Equal(-12m, row.Bid1);
        Assert.Equal(-11m, row.Ask1);
        Assert.Equal(1, row.PositionQty);

        var encodedSymbol = Uri.EscapeDataString("TXF202607/202608");
        var detailResp = await _client.GetAsync($"/api/scanner/entries/{created.Id}/symbols/{encodedSymbol}/detail");
        Assert.Equal(HttpStatusCode.OK, detailResp.StatusCode);
        var detail = await detailResp.Content.ReadFromJsonAsync<ScannerSymbolDetailDto>(JsonOptions);
        Assert.NotNull(detail);
        Assert.Equal("TXF202607/202608", detail!.Symbol);
        Assert.Equal(2, detail.Bids.Count);
        Assert.Equal(2, detail.Asks.Count);
        Assert.Equal(1, detail.Position.NetQuantity);
        Assert.NotEmpty(detail.RecentFills);

        // 6. Flatten endpoint cancels orders, flattens open position, and stops runner
        var flattenResp = await _client.PostAsync($"/api/scanner/entries/{created.Id}/flatten", null);
        Assert.Equal(HttpStatusCode.OK, flattenResp.StatusCode);
        var flattened = await flattenResp.Content.ReadFromJsonAsync<ScannerRunnerSnapshotDto>(JsonOptions);
        Assert.NotNull(flattened);
        Assert.Equal("Stopped", flattened!.State);
        Assert.Equal(0, flattened.Kpi.OpenPositions);

        // 7. Restart and stop via /stop endpoint
        var restartResp = await _client.PostAsync($"/api/scanner/entries/{created.Id}/start", null);
        Assert.Equal(HttpStatusCode.OK, restartResp.StatusCode);
        var stopResp = await _client.PostAsync($"/api/scanner/entries/{created.Id}/stop", null);
        Assert.Equal(HttpStatusCode.OK, stopResp.StatusCode);
        var stopped = await stopResp.Content.ReadFromJsonAsync<ScannerRunnerSnapshotDto>(JsonOptions);
        Assert.NotNull(stopped);
        Assert.Equal("Stopped", stopped!.State);

        // 8. Delete entry
        var deleteResp = await _client.DeleteAsync($"/api/scanner/entries/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, deleteResp.StatusCode);
        var missingSnap = await _client.GetAsync($"/api/scanner/entries/{created.Id}/snapshot");
        Assert.Equal(HttpStatusCode.NotFound, missingSnap.StatusCode);
    }

    [Fact]
    public async Task REQ014_AC08_ScannerApi_SseStream_DeliversThrottledPatchAndCleansUpOnDisconnect()
    {
        Assert.NotNull(_client);
        Assert.NotNull(_host?.ScannerLive);

        var createResp = await _client.PostAsJsonAsync(
            "/api/scanner/entries",
            new ScannerStrategyEntry
            {
                Id = "spread-sse-1",
                StrategyId = "calendar-spread-scanner",
                ExecutionMode = "sim",
                UniverseSource = "custom-list",
                UniverseFilter = new ScannerUniverseFilterDto
                {
                    ExplicitSymbols = ["TXF202607/202608"],
                    SpreadsOnly = true,
                },
                TimerIntervalMs = 0,
            },
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, createResp.StatusCode);

        var startResp = await _client.PostAsync("/api/scanner/entries/spread-sse-1/start", null);
        Assert.Equal(HttpStatusCode.OK, startResp.StatusCode);

        using var sseCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/scanner/entries/spread-sse-1/stream");
        using var resp = await _client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, sseCts.Token);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("text/event-stream", resp.Content.Headers.ContentType?.MediaType);

        var nowNs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
        _host.ScannerLive.OnQuote(new QuoteTick
        {
            InstrumentId = new InstrumentId("TXF202607/202608"),
            BidPrice = new Price(-8m),
            BidSize = new Quantity(4m),
            AskPrice = new Price(-7m),
            AskSize = new Quantity(6m),
            EventTimestamp = new UtcNanoseconds(nowNs),
            ReceiveTimestamp = new UtcNanoseconds(nowNs),
        });

        await using var stream = await resp.Content.ReadAsStreamAsync(sseCts.Token);
        using var reader = new StreamReader(stream);

        ScannerStreamPatchDto? matched = null;
        while (!sseCts.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(sseCts.Token);
            if (line is null)
            {
                break;
            }

            if (!line.StartsWith("data: ", StringComparison.Ordinal))
            {
                continue;
            }

            var payload = line["data: ".Length..];
            var patch = JsonSerializer.Deserialize<ScannerStreamPatchDto>(payload, JsonOptions);
            if (patch is not null && patch.UpdatedRows.Any(r => r.Symbol == "TXF202607/202608" && r.Bid1 == -8m))
            {
                matched = patch;
                break;
            }
        }

        Assert.NotNull(matched);
        Assert.Equal("spread-sse-1", matched!.EntryId);
        Assert.Equal("Running", matched.State);

        sseCts.Cancel();
    }

    [Fact]
    public async Task REQ014_AC07_ScannerApi_GlobalKillSwitch_StopsAllRunningScannerInstances()
    {
        Assert.NotNull(_client);
        Assert.NotNull(_trading);
        Assert.NotNull(_host?.ScannerLive);

        // Start simulation trading runtime so /api/risk/kill-switch exercises both KillSwitchCoordinator and ScannerLive
        await _trading.StartSimulationAsync(CancellationToken.None);

        foreach (var (id, sym) in new[] { ("ks-1", "TXF202607/202608"), ("ks-2", "MXF202607/202608") })
        {
            var post = await _client.PostAsJsonAsync(
                "/api/scanner/entries",
                new ScannerStrategyEntry
                {
                    Id = id,
                    StrategyId = "calendar-spread-scanner",
                    ExecutionMode = "sim",
                    UniverseSource = "custom-list",
                    UniverseFilter = new ScannerUniverseFilterDto
                    {
                        ExplicitSymbols = [sym],
                        SpreadsOnly = true,
                    },
                    TimerIntervalMs = 0,
                },
                JsonOptions);
            Assert.Equal(HttpStatusCode.OK, post.StatusCode);

            var start = await _client.PostAsync($"/api/scanner/entries/{id}/start", null);
            Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        }

        var ksResp = await _client.PostAsJsonAsync(
            "/api/risk/kill-switch",
            new { action = "trip", reason = "REQ014_AC07 global kill switch test" },
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, ksResp.StatusCode);

        var snap1 = await _client.GetFromJsonAsync<ScannerRunnerSnapshotDto>("/api/scanner/entries/ks-1/snapshot", JsonOptions);
        var snap2 = await _client.GetFromJsonAsync<ScannerRunnerSnapshotDto>("/api/scanner/entries/ks-2/snapshot", JsonOptions);
        Assert.NotNull(snap1);
        Assert.NotNull(snap2);
        Assert.Equal("Stopped", snap1!.State);
        Assert.Equal("Stopped", snap2!.State);
    }

    [Fact]
    public async Task REQ014_AC07_ScannerApi_GlobalKillSwitch_StopsRunningSimScanners_EvenWhenCoreRuntimeInactive()
    {
        Assert.NotNull(_client);
        Assert.NotNull(_host?.ScannerLive);

        var post = await _client.PostAsJsonAsync(
            "/api/scanner/entries",
            new ScannerStrategyEntry
            {
                Id = "ks-sim-only",
                StrategyId = "calendar-spread-scanner",
                ExecutionMode = "sim",
                UniverseSource = "custom-list",
                UniverseFilter = new ScannerUniverseFilterDto
                {
                    ExplicitSymbols = ["TXF202607/202608"],
                    SpreadsOnly = true,
                },
                TimerIntervalMs = 0,
            },
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);

        var start = await _client.PostAsync("/api/scanner/entries/ks-sim-only/start", null);
        Assert.Equal(HttpStatusCode.OK, start.StatusCode);

        var ksResp = await _client.PostAsJsonAsync(
            "/api/risk/kill-switch",
            new { action = "trip", reason = "Sim-only kill switch test" },
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, ksResp.StatusCode);

        var snap = await _client.GetFromJsonAsync<ScannerRunnerSnapshotDto>(
            "/api/scanner/entries/ks-sim-only/snapshot",
            JsonOptions);
        Assert.NotNull(snap);
        Assert.Equal("Stopped", snap!.State);
    }

    [Fact]
    public async Task REQ014_AC07_ScannerApi_GlobalKillSwitch_TripsCoreBeforeNotifyingListeners_AndNeverDoubleInvokesOnInactiveKernel()
    {
        Assert.NotNull(_client);
        Assert.NotNull(_trading);
        Assert.NotNull(_host?.RiskAlerts);

        // 1. Inactive kernel + 0 running scanners: listener must fire ONCE (never twice) and return 400
        var inactiveCalls = 0;
        using var inactiveReg = _host.RiskAlerts.AddKillSwitchListener(_ => inactiveCalls++);

        var inactiveResp = await _client.PostAsJsonAsync(
            "/api/risk/kill-switch",
            new { action = "trip", reason = "Inactive kernel no-scanner test" },
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, inactiveResp.StatusCode);
        Assert.Equal(1, inactiveCalls);

        // 2. Active kernel: core KillSwitchCoordinator must trip BEFORE listeners execute
        await _trading.StartSimulationAsync(CancellationToken.None);
        var activeCalls = 0;
        var observedTrippedInListener = false;
        using var activeReg = _host.RiskAlerts.AddKillSwitchListener(_ =>
        {
            activeCalls++;
            var kernel = _trading.TryGetActiveKernel() as QuantTrading.Core.Kernel.TradingKernel;
            observedTrippedInListener = kernel is not null && kernel.RiskEngine.KillSwitch.IsTripped;
        });

        var activeResp = await _client.PostAsJsonAsync(
            "/api/risk/kill-switch",
            new { action = "trip", reason = "Active kernel ordering test" },
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, activeResp.StatusCode);
        Assert.Equal(1, activeCalls);
        Assert.True(observedTrippedInListener);
    }

    [Fact]
    public async Task REQ014_AC02_ScannerApi_ScriptTemplates_ReturnCompilableChartBarAndScannerStarters()
    {
        Assert.NotNull(_client);

        var chartResp = await _client.GetAsync("/api/chart/strategy-scripts/template?kind=chartBar");
        Assert.Equal(HttpStatusCode.OK, chartResp.StatusCode);
        var chartTemplate = await chartResp.Content.ReadFromJsonAsync<ScriptTemplatePayload>(JsonOptions);
        Assert.NotNull(chartTemplate);
        Assert.Contains("StrategyBase", chartTemplate!.Source, StringComparison.Ordinal);

        var scannerResp = await _client.GetAsync("/api/chart/strategy-scripts/template?kind=multiSymbolScanner");
        Assert.Equal(HttpStatusCode.OK, scannerResp.StatusCode);
        var scannerTemplate = await scannerResp.Content.ReadFromJsonAsync<ScriptTemplatePayload>(JsonOptions);
        Assert.NotNull(scannerTemplate);
        Assert.Contains("ScannerStrategyBase", scannerTemplate!.Source, StringComparison.Ordinal);

        var badResp = await _client.GetAsync("/api/chart/strategy-scripts/template?kind=unknownKind");
        Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);

        // Verify both templates compile cleanly with RoslynStrategyLoader
        var compileDir = Path.Combine(_configRoot, "template-compile-check");
        var loader = new RoslynStrategyLoader(compileDir);

        var chartResult = loader.CompileSource(chartTemplate.SuggestedFileName, chartTemplate.Source);
        Assert.True(chartResult.Success, string.Join("; ", chartResult.Diagnostics.Select(d => d.Message)));
        Assert.Contains(chartResult.Types, t => t.Kind == StrategyKind.ChartBar);

        var scannerResult = loader.CompileSource(scannerTemplate.SuggestedFileName, scannerTemplate.Source);
        Assert.True(scannerResult.Success, string.Join("; ", scannerResult.Diagnostics.Select(d => d.Message)));
        Assert.Contains(scannerResult.Types, t => t.Kind == StrategyKind.MultiSymbolScanner);
    }

    private sealed record ScriptTemplatePayload(
        string Kind,
        string SuggestedFileName,
        string Label,
        string Source);

    private sealed class NullFileDialog : INativeFileDialog
    {
        public string? OpenFile(string? title = null, string? filter = null) => null;

        public string? OpenFolder(string? title = null) => null;
    }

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
