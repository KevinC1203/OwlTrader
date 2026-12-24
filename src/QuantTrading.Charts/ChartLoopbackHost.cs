namespace QuantTrading.Charts;

using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

public sealed class ChartLoopbackHost : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly ChartReadService _read;
    private readonly ChartTradingService _trade;
    private readonly ChartLiveBarHub _liveHub;
    private readonly string _webRoot;
    private readonly string _defaultSymbol;
    private readonly string _defaultExchange;
    private WebApplication? _app;
    private Task? _runTask;

    public ChartLoopbackHost(
        ChartReadService read,
        ChartTradingService trade,
        ChartLiveBarHub liveHub,
        string webRoot,
        string defaultSymbol,
        string defaultExchange)
    {
        _read = read;
        _trade = trade;
        _liveHub = liveHub;
        _webRoot = webRoot;
        _defaultSymbol = defaultSymbol;
        _defaultExchange = defaultExchange;
    }

    public Uri BaseUri { get; private set; } = new("http://127.0.0.1:8765");

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_app is not null)
        {
            return;
        }

        var reservedPort = ReserveLoopbackPort();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls($"http://127.0.0.1:{reservedPort}");
        var app = builder.Build();
        _liveHub.Start();

        app.Use(async (context, next) =>
        {
            context.Response.Headers.Append("Cache-Control", "no-cache");
            await next(context).ConfigureAwait(false);
        });

        app.UseDefaultFiles(new DefaultFilesOptions
        {
            FileProvider = new PhysicalFileProvider(_webRoot),
        });
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(_webRoot),
        });

        MapApi(app);
        _app = app;
        BaseUri = new Uri($"http://127.0.0.1:{reservedPort}");
        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        _runTask = ((IHost)app).WaitForShutdownAsync(cancellationToken);
    }

    private void MapApi(WebApplication app)
    {
        app.MapGet("/api/config", () => _read.GetConfig(_defaultSymbol, _defaultExchange));

        app.MapGet("/api/bars", async (HttpContext http, CancellationToken ct) =>
        {
            var q = http.Request.Query;
            var bars = await _read.GetBarsAsync(
                q["symbol"]!,
                q["exchange"]!,
                q["interval"]!,
                ParseLong(q["from"]),
                ParseLong(q["to"]),
                ParseInt(q["countBack"]),
                ct).ConfigureAwait(false);
            return Results.Json(new { bars });
        });

        app.MapGet("/api/bars/page", async (HttpContext http, CancellationToken ct) =>
        {
            var q = http.Request.Query;
            var page = await _read.GetBarsPageAsync(
                q["symbol"]!,
                q["exchange"]!,
                q["interval"]!,
                ParseLong(q["before"]) ?? 0,
                ParseInt(q["countBack"]) ?? 200,
                ct).ConfigureAwait(false);
            return Results.Json(page);
        });

        app.MapGet("/api/symbols/search", (HttpContext http) =>
        {
            var q = http.Request.Query["q"].ToString();
            return Results.Json(new { matches = _read.SearchSymbols(q) });
        });

        app.MapPost("/api/trading/place", async (HttpContext http, CancellationToken ct) =>
        {
            var request = await JsonSerializer.DeserializeAsync<ChartPlaceOrderRequest>(
                http.Request.Body,
                JsonOptions,
                ct).ConfigureAwait(false);
            if (request is null)
            {
                return Results.BadRequest();
            }

            try
            {
                var orderId = await _trade.PlaceOrderAsync(request, ct).ConfigureAwait(false);
                return Results.Json(new { orderId });
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/trading/cancel", async (HttpContext http, CancellationToken ct) =>
        {
            var request = await JsonSerializer.DeserializeAsync<ChartCancelOrderRequest>(
                http.Request.Body,
                JsonOptions,
                ct).ConfigureAwait(false);
            if (request is null)
            {
                return Results.BadRequest();
            }

            try
            {
                await _trade.CancelOrderAsync(request, ct).ConfigureAwait(false);
                return Results.Ok();
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapGet("/api/trading/snapshot", (HttpContext http) =>
        {
            var accountId = http.Request.Query["accountId"].ToString();
            if (string.IsNullOrWhiteSpace(accountId))
            {
                return Results.BadRequest("accountId is required.");
            }

            var snapshot = _trade.GetSnapshot(new QuantTrading.Domain.AccountId(accountId));
            return Results.Json(new
            {
                orders = snapshot.Orders,
                positions = snapshot.Positions,
            });
        });

        app.MapGet("/api/stream/bars", async (HttpContext http, CancellationToken ct) =>
        {
            var q = http.Request.Query;
            var symbol = q["symbol"].ToString();
            var exchange = q["exchange"].ToString();
            var interval = q["interval"].ToString();
            http.Response.Headers.ContentType = "text/event-stream";
            http.Response.Headers.CacheControl = "no-cache";
            await http.Response.StartAsync(ct).ConfigureAwait(false);

            var outbound = Channel.CreateUnbounded<string>();
            using var subscription = _liveHub.Subscribe(
                symbol,
                exchange,
                interval,
                bytes => outbound.Writer.TryWrite(Encoding.UTF8.GetString(bytes)));

            try
            {
                await foreach (var payload in outbound.Reader.ReadAllAsync(ct).ConfigureAwait(false))
                {
                    await http.Response.WriteAsync($"data: {payload}\n\n", ct).ConfigureAwait(false);
                    await http.Response.Body.FlushAsync(ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                outbound.Writer.TryComplete();
            }
        });
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync().ConfigureAwait(false);
            await _app.DisposeAsync().ConfigureAwait(false);
        }

        if (_runTask is not null)
        {
            try
            {
                await _runTask.ConfigureAwait(false);
            }
            catch
            {
            }
        }

        await _liveHub.DisposeAsync().ConfigureAwait(false);
    }

    private static int ReserveLoopbackPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static long? ParseLong(string? value) =>
        long.TryParse(value, out var parsed) ? parsed : null;

    private static int? ParseInt(string? value) =>
        int.TryParse(value, out var parsed) ? parsed : null;
}