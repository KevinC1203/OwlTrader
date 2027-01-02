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
using Microsoft.Extensions.Logging;
using QuantTrading.Application;
using QuantTrading.Application.Taifex;
using QuantTrading.DataCatalog.Taifex;
using QuantTrading.TradingCalendar;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Abstractions.RuntimeLogging;
using QuantTrading.Charts.Logging;
using QuantTrading.Charts.Scanner;
using QuantTrading.Charts.Settings;
using QuantTrading.DataCatalog;
using QuantTrading.Risk;
using QuantTrading.Risk.Alerts;
using QuantTrading.Strategy;
using QuantTrading.Strategy.Roslyn;
using System.Text.Json.Serialization;

public sealed class ChartLoopbackHost : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = ChartApiJson.Options;

    private static IResult WriteJson(object? value) => Results.Json(value, JsonOptions);

    private readonly ChartReadService _read;
    private readonly ChartTradingService _trade;
    private readonly ChartLiveBarHub _liveHub;
    private readonly string _webRoot;
    private readonly string _defaultSymbol;
    private readonly string _defaultExchange;
    private readonly DesktopHostServices? _desktop;
    private readonly SymbolSettingsStore? _symbolSettings;
    private readonly BrokerSymbolCatalogService? _brokerCatalog;
    private readonly IRuntimeLogSink _runtimeLogs;
    private readonly ChartMarketDepthCache _marketDepth;
    private readonly SessionTemplateStore? _sessionTemplates;
    private readonly ScannerStrategyLiveService? _scannerLive;
    private WebApplication? _app;
    private Task? _runTask;

    public ChartLoopbackHost(
        ChartReadService read,
        ChartTradingService trade,
        ChartLiveBarHub liveHub,
        string webRoot,
        string defaultSymbol,
        string defaultExchange,
        DesktopHostServices? desktop = null,
        SymbolSettingsStore? symbolSettings = null,
        BrokerSymbolCatalogService? brokerCatalog = null,
        IRuntimeLogSink? runtimeLogs = null,
        ChartMarketDepthCache? marketDepth = null,
        SessionTemplateStore? sessionTemplates = null,
        ScannerStrategyLiveService? scannerLive = null)
    {
        _read = read;
        _trade = trade;
        _liveHub = liveHub;
        _webRoot = webRoot;
        _defaultSymbol = defaultSymbol;
        _defaultExchange = defaultExchange;
        _desktop = desktop;
        _symbolSettings = symbolSettings;
        _brokerCatalog = brokerCatalog;
        _runtimeLogs = runtimeLogs ?? new RuntimeLogStore();
        _marketDepth = marketDepth ?? new ChartMarketDepthCache();
        _sessionTemplates = sessionTemplates;
        _scannerLive = scannerLive ?? desktop?.ScannerLive;
    }

    public IRuntimeLogSink RuntimeLogs => _runtimeLogs;

    public ScannerStrategyLiveService? ScannerLive => _scannerLive;

    internal DesktopRiskAlertService? RiskAlerts => _desktop?.RiskAlerts;

    public Uri BaseUri { get; private set; } = new("http://127.0.0.1:8765");

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_app is not null)
        {
            return;
        }

        var reservedPort = ReserveLoopbackPort();
        var builder = WebApplication.CreateBuilder();
        builder.Logging.AddProvider(new RuntimeLoggingLoggerProvider(_runtimeLogs));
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
        MapSymbolSettingsApi(app);
        MapDesktopApi(app);
        MapScannerApi(app);
        _app = app;
        BaseUri = new Uri($"http://127.0.0.1:{reservedPort}");
        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        _runTask = ((IHost)app).WaitForShutdownAsync(cancellationToken);
        _runtimeLogs.LogSystem(
            RuntimeLogLevel.Info,
            "ChartHost",
            $"Chart loopback host listening on {BaseUri}.");
    }

    private void MapApi(WebApplication app)
    {
        app.MapGet("/api/logs", (HttpContext http) =>
        {
            try
            {
                var options = RuntimeLogApiMapper.ParseQuery(http.Request.Query);
                return WriteJson(RuntimeLogApiMapper.ToListResponse(_runtimeLogs, options));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(ex.Message);
            }
        });

        app.MapPost("/api/logs/clear", (HttpContext http) =>
        {
            try
            {
                var categoryRaw = http.Request.Query["category"].ToString();
                var category = string.IsNullOrWhiteSpace(categoryRaw)
                    ? null
                    : RuntimeLogApiMapper.ParseCategory(categoryRaw);
                _runtimeLogs.Clear(category);
                return Results.Ok();
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(ex.Message);
            }
        });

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
                ct,
                q["session"]).ConfigureAwait(false);
            return WriteJson(new { bars });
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
                ct,
                q["session"]).ConfigureAwait(false);
            return WriteJson(page);
        });

        app.MapGet("/api/symbols/search", async (HttpContext http, CancellationToken ct) =>
        {
            var q = http.Request.Query["q"].ToString();
            var source = SymbolSearchSourceModeParser.Parse(http.Request.Query["source"]);
            if (_brokerCatalog is not null)
            {
                return WriteJson(await _brokerCatalog.SearchAsync(q, source, ct).ConfigureAwait(false));
            }

            return WriteJson(new
            {
                supported = false,
                connected = false,
                searchSource = source.ToString().ToLowerInvariant(),
                brokerDisconnectedHint = source == SymbolSearchSourceMode.Broker ? "尚未連線富邦 API" : null,
                matches = _read.SearchSymbols(q, source),
            });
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
                var result = await _trade.PlaceOrderAsync(request, ct).ConfigureAwait(false);
                return WriteJson(new
                {
                    accepted = result.Accepted,
                    orderId = result.OrderId,
                    errorCode = result.ErrorCode,
                    message = result.Message,
                });
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/orders/{orderId}/modify", async (string orderId, HttpContext http, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(orderId))
            {
                return Results.BadRequest(new { message = "orderId is required." });
            }

            ChartModifyOrderRequest? request;
            try
            {
                request = await JsonSerializer.DeserializeAsync<ChartModifyOrderRequest>(
                    http.Request.Body,
                    JsonOptions,
                    ct).ConfigureAwait(false);
            }
            catch (JsonException ex)
            {
                return Results.BadRequest(new { message = "Request body must be valid JSON.", detail = ex.Message });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            try
            {
                var result = await _trade
                    .ModifyOrderAsync(new OrderId(orderId), request, ct)
                    .ConfigureAwait(false);
                if (!result.Accepted)
                {
                    return Results.BadRequest(new
                    {
                        accepted = false,
                        orderId = result.OrderId,
                        errorCode = result.ErrorCode,
                        message = result.Message,
                    });
                }

                return WriteJson(new
                {
                    accepted = result.Accepted,
                    orderId = result.OrderId,
                    errorCode = result.ErrorCode,
                    message = result.Message,
                });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { message = ex.Message });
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
                var result = await _trade.CancelOrderAsync(request, ct).ConfigureAwait(false);
                return WriteJson(new
                {
                    accepted = result.Accepted,
                    orderId = result.OrderId,
                    errorCode = result.ErrorCode,
                    message = result.Message,
                });
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapGet("/api/trading/snapshot", async (HttpContext http, CancellationToken ct) =>
        {
            var accountId = http.Request.Query["accountId"].ToString();
            if (string.IsNullOrWhiteSpace(accountId))
            {
                return Results.BadRequest("accountId is required.");
            }

            var snapshot = await _trade
                .GetSnapshotAsync(new QuantTrading.Domain.AccountId(accountId), ct)
                .ConfigureAwait(false);
            var chartSymbol = http.Request.Query["chartSymbol"].ToString();
            var symbolScope = string.IsNullOrWhiteSpace(chartSymbol) || _symbolSettings is null
                ? null
                : ChartSymbolScopeHelper.TryBuildScope(
                    _symbolSettings,
                    chartSymbol,
                    DateTimeOffset.UtcNow,
                    _desktop?.MarketData?.Catalog);
            return WriteJson(new
            {
                orders = snapshot.Orders,
                positions = snapshot.Positions,
                fills = snapshot.Fills,
                syncWarning = snapshot.SyncWarning,
                symbolScope,
            });
        });

        app.MapGet("/api/marketdata/depth", (HttpContext http) =>
        {
            var symbol = http.Request.Query["symbol"].ToString();
            if (string.IsNullOrWhiteSpace(symbol))
            {
                return Results.BadRequest("symbol is required.");
            }

            var dto = ResolveDepth(symbol);
            return WriteJson(dto ?? new ChartMarketDepthDto(0, [], [], 0));
        });

        app.MapGet("/api/stream/depth", async (HttpContext http, CancellationToken ct) =>
        {
            var symbol = http.Request.Query["symbol"].ToString();
            var exchange = http.Request.Query["exchange"].ToString();
            var session = string.IsNullOrWhiteSpace(http.Request.Query["session"]) ? "regular" : http.Request.Query["session"].ToString();
            if (string.IsNullOrWhiteSpace(symbol))
            {
                return Results.BadRequest("symbol is required.");
            }

            await EnsureDepthSubscriptionAsync(symbol, exchange, session, ct).ConfigureAwait(false);

            http.Response.Headers.ContentType = "text/event-stream";
            http.Response.Headers.CacheControl = "no-cache";
            await http.Response.StartAsync(ct).ConfigureAwait(false);

            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var dto = ResolveDepth(symbol) ?? new ChartMarketDepthDto(0, [], [], 0);
                    var json = JsonSerializer.Serialize(dto, JsonOptions);
                    await http.Response.WriteAsync($"data: {json}\n\n", ct).ConfigureAwait(false);
                    await http.Response.Body.FlushAsync(ct).ConfigureAwait(false);
                    await Task.Delay(300, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }

            return Results.Empty;
        });

        app.MapGet("/api/stream/bars", async (HttpContext http, CancellationToken ct) =>
        {
            var q = http.Request.Query;
            var symbol = q["symbol"].ToString();
            var exchange = q["exchange"].ToString();
            var interval = q["interval"].ToString();
            var session = string.IsNullOrWhiteSpace(q["session"]) ? "regular" : q["session"].ToString();
            if (_desktop?.MarketData is { IsQuoteSessionActive: true } marketData)
            {
                try
                {
                    var brokerId = SymbolSettingsExecutionHelper.TryResolveMarketDataInstrumentId(
                        _symbolSettings,
                        symbol,
                        DateTimeOffset.UtcNow,
                        _desktop?.MarketData?.Catalog);
                    var slot = _symbolSettings?.TryResolveLiveQuotePersistenceSlot(
                        symbol,
                        DateTimeOffset.UtcNow,
                        _desktop?.MarketData?.Catalog);
                    await marketData.SubscribeAsync(
                        symbol,
                        session,
                        brokerId,
                        slot?.StorageSourceId,
                        slot?.SymbolCode,
                        ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is InvalidOperationException or IOException)
                {
                }
            }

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

        IResult HandleScriptTemplate(HttpContext http)
        {
            try
            {
                var kind = http.Request.Query["kind"].ToString();
                return WriteJson(ChartStrategyScriptService.GetTemplate(kind));
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }

        app.MapGet("/api/chart/strategy-scripts/template", HandleScriptTemplate);
        app.MapGet("/api/chart/strategies/scripts/template", HandleScriptTemplate);
    }

    private void MapSymbolSettingsApi(WebApplication app)
    {
        if (_symbolSettings is null)
        {
            return;
        }

        var store = _symbolSettings;
        app.MapGet("/api/symbols", () => WriteJson(SymbolSettingsApi.ListSymbols(store)));

        app.MapGet("/api/symbols/{symbol}", (string symbol) =>
        {
            try
            {
                return WriteJson(SymbolSettingsApi.GetSymbol(store, symbol));
            }
            catch (KeyNotFoundException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status404NotFound);
            }
        });

        app.MapPost("/api/symbols", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var dto = await SymbolSettingsApi.DeserializeSymbolDtoAsync(http.Request.Body, ct).ConfigureAwait(false);
                var def = SymbolSettingsApi.ParseAndValidate(dto);
                if (store.TryGet(def.Symbol) is not null)
                {
                    return Results.Problem($"Symbol {def.Symbol} already exists.", statusCode: StatusCodes.Status409Conflict);
                }

                store.SaveCustom(def);
                _runtimeLogs.LogSystem(RuntimeLogLevel.Info, "SymbolSettings", $"Created symbol {def.Symbol}.");
                return WriteJson(SymbolSettingsApi.GetSymbol(store, def.Symbol));
            }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or FormatException or ArgumentException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPut("/api/symbols/{symbol}", async (string symbol, HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var dto = await SymbolSettingsApi.DeserializeSymbolDtoAsync(http.Request.Body, ct).ConfigureAwait(false);
                var def = SymbolSettingsApi.ParseAndValidate(dto);
                if (!string.Equals(def.Symbol, symbol, StringComparison.OrdinalIgnoreCase))
                {
                    return Results.Problem("Symbol in body must match URL.", statusCode: StatusCodes.Status400BadRequest);
                }

                if (store.TryGet(symbol) is { IsBuiltIn: true })
                {
                    return Results.Problem("Built-in symbols cannot be modified.", statusCode: StatusCodes.Status400BadRequest);
                }

                store.SaveCustom(def);
                _runtimeLogs.LogSystem(RuntimeLogLevel.Info, "SymbolSettings", $"Updated symbol {def.Symbol}.");
                return WriteJson(SymbolSettingsApi.GetSymbol(store, def.Symbol));
            }
            catch (KeyNotFoundException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status404NotFound);
            }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or FormatException or ArgumentException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapDelete("/api/symbols/{symbol}", (string symbol) =>
        {
            try
            {
                store.DeleteCustom(symbol);
                _runtimeLogs.LogSystem(RuntimeLogLevel.Info, "SymbolSettings", $"Deleted custom symbol {symbol}.");
                return Results.NoContent();
            }
            catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/symbols/preview-rollover", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var dto = await SymbolSettingsApi.DeserializeSymbolDtoAsync(http.Request.Body, ct).ConfigureAwait(false);
                return WriteJson(SymbolSettingsApi.PreviewRollover(store, dto));
            }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or FormatException or ArgumentException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        var dictionary = store.Dictionary;
        var sessionTemplates = _sessionTemplates;
        if (sessionTemplates is not null)
        {
            app.MapGet("/api/session-templates", () => WriteJson(new
            {
                templates = sessionTemplates.List().Select(SessionTemplateApi.ToDto).ToList(),
            }));

            app.MapPut("/api/session-templates/{id}", async (string id, HttpContext http, CancellationToken ct) =>
            {
                try
                {
                    var entry = await SessionTemplateApi.DeserializeAsync(http.Request.Body, id, ct).ConfigureAwait(false);
                    sessionTemplates.Save(entry);
                    return WriteJson(SessionTemplateApi.ToDto(entry));
                }
                catch (Exception ex) when (ex is InvalidDataException)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
                }
            });

            app.MapDelete("/api/session-templates/{id}", (string id) =>
            {
                try
                {
                    sessionTemplates.Delete(id);
                    return Results.NoContent();
                }
                catch (InvalidOperationException ex)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status404NotFound);
                }
            });
        }

        if (dictionary is not null)
        {
            app.MapGet("/api/symbol-dictionary", () => WriteJson(new
            {
                entries = dictionary.List().Select(SymbolSettingsApi.ToDictionaryApi).ToList(),
            }));

            app.MapPut("/api/symbol-dictionary/{root}", async (string root, HttpContext http, CancellationToken ct) =>
            {
                try
                {
                    var entry = await SymbolSettingsApi.DeserializeDictionaryEntryAsync(http.Request.Body, root, ct)
                        .ConfigureAwait(false);
                    dictionary.Save(entry);
                    return WriteJson(SymbolSettingsApi.ToDictionaryApi(entry));
                }
                catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
                }
            });

            app.MapDelete("/api/symbol-dictionary/{root}", (string root) =>
            {
                try
                {
                    dictionary.Delete(root);
                    return Results.NoContent();
                }
                catch (InvalidOperationException ex)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status404NotFound);
                }
            });
        }

        app.MapPost("/api/symbols/import-list", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var payload = await SymbolSettingsApi.DeserializeSymbolListImportAsync(http.Request.Body, ct)
                    .ConfigureAwait(false);
                var count = store.ImportSymbolList(payload.Rows, payload.DefaultDataSource ?? "custom");
                return WriteJson(new { imported = count });
            }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapGet("/api/symbols/{symbol}/source-mapping", (string symbol) =>
        {
            try
            {
                return WriteJson(SymbolSettingsApi.GetSourceMapping(store, symbol));
            }
            catch (KeyNotFoundException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status404NotFound);
            }
        });

        app.MapPut("/api/symbols/{symbol}/source-mapping", async (string symbol, HttpContext http, CancellationToken ct) =>
        {
            try
            {
                _ = store.GetRequired(symbol);
                var dto = await SymbolSettingsApi.DeserializeSourceMappingDtoAsync(http.Request.Body, ct).ConfigureAwait(false);
                var mapping = SymbolSettingsApi.ParseSourceMapping(dto);
                store.SaveSourceMapping(symbol, mapping);
                _runtimeLogs.LogSystem(RuntimeLogLevel.Info, "SymbolSettings", $"Updated source mapping for {symbol}.");
                return WriteJson(SymbolSettingsApi.GetSourceMapping(store, symbol));
            }
            catch (KeyNotFoundException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status404NotFound);
            }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or FormatException or ArgumentException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/symbols/{symbol}/source-mapping/apply-taiwan-presets", (string symbol) =>
        {
            try
            {
                _ = store.GetRequired(symbol);
                var mapping = store.ApplyTaiwanFuturesPreset(symbol);
                _runtimeLogs.LogSystem(RuntimeLogLevel.Info, "SymbolSettings", $"Applied Taiwan futures preset mapping for {symbol}.");
                return WriteJson(new
                {
                    symbol = symbol.Trim().ToUpperInvariant(),
                    mapping = SymbolSettingsJson.FromSourceMapping(mapping),
                });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status404NotFound);
            }
        });

        if (_brokerCatalog is not null)
        {
            var catalog = _brokerCatalog;
            app.MapGet("/api/symbols/broker-catalog/status", async (CancellationToken ct) =>
                WriteJson(await catalog.GetStatusAsync(ct).ConfigureAwait(false)));

            app.MapGet("/api/symbols/broker-spec", async (HttpContext http, CancellationToken ct) =>
            {
                var symbol = http.Request.Query["symbol"].ToString();
                var exchange = http.Request.Query["exchange"].ToString();
                if (string.IsNullOrWhiteSpace(symbol))
                {
                    return Results.BadRequest(new { message = "symbol is required." });
                }

                return WriteJson(await catalog.GetBrokerSpecAsync(symbol, string.IsNullOrWhiteSpace(exchange) ? null : exchange, ct)
                    .ConfigureAwait(false));
            });
        }
    }

    private void MapDesktopApi(WebApplication app)
    {
        if (_desktop is null)
        {
            return;
        }

        var settings = _desktop.Settings;
        var runtime = _desktop.Runtime;
        var secrets = _desktop.Secrets;
        var dialog = _desktop.FileDialog;

        app.MapGet("/api/settings/manifest", () => WriteJson(settings.GetManifest()));

        app.MapGet("/api/settings/{document}", (string document) =>
        {
            try
            {
                return Results.Text(settings.ReadDocument(document), "application/json");
            }
            catch (Exception ex) when (ex is ArgumentOutOfRangeException or FileNotFoundException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPut("/api/settings/{document}", async (string document, HttpContext http, CancellationToken ct) =>
        {
            try
            {
                using var reader = new StreamReader(http.Request.Body);
                var json = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
                settings.WriteDocument(document, json);
                return Results.Ok();
            }
            catch (Exception ex) when (ex is ArgumentOutOfRangeException or InvalidOperationException or InvalidDataException or JsonException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/settings/instruments/import-template", () =>
        {
            try
            {
                settings.ImportInstrumentsTemplate();
                return Results.Ok();
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapGet("/api/settings/secrets/{connectionRef}", (string connectionRef) =>
            WriteJson(settings.ReadSecretsMetadata(connectionRef, secrets)));

        app.MapPut("/api/settings/secrets/{connectionRef}", async (string connectionRef, HttpContext http, CancellationToken ct) =>
        {
            try
            {
                using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: ct).ConfigureAwait(false);
                settings.WriteSecrets(connectionRef, doc.RootElement, secrets);
                return WriteJson(settings.ReadSecretsMetadata(connectionRef, secrets));
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapGet("/api/runtime/status", () => WriteJson(runtime.GetStatus()));
        app.MapGet("/api/runtime/accounts", () => WriteJson(new { accounts = runtime.ListAccounts() }));

        var riskAlerts = _desktop.RiskAlerts;
        if (riskAlerts is not null)
        {
            app.MapGet("/api/risk/status", () => WriteJson(riskAlerts.GetRiskStatus()));

            app.MapPost("/api/risk/kill-switch", async (HttpContext http, CancellationToken ct) =>
            {
                _ = ct;
                try
                {
                    using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: ct).ConfigureAwait(false);
                    var action = doc.RootElement.TryGetProperty("action", out var act)
                        ? act.GetString()
                        : null;
                    var reason = doc.RootElement.TryGetProperty("reason", out var r)
                        ? r.GetString()
                        : "Manual kill switch";
                    if (string.Equals(action, "reset", StringComparison.OrdinalIgnoreCase))
                    {
                        riskAlerts.ResetKillSwitch();
                        return WriteJson(riskAlerts.GetRiskStatus());
                    }

                    var effectiveReason = reason ?? "Manual kill switch";
                    var activeScannersBefore = _scannerLive?.ActiveOrExposedSessionCount ?? 0;
                    KillSwitchFlattenResult flatten;
                    try
                    {
                        flatten = riskAlerts.TripKillSwitch(effectiveReason);
                    }
                    catch (InvalidOperationException) when (runtime.Trading.TryGetActiveKernel() is null && activeScannersBefore > 0)
                    {
                        var remainingActiveScanners = _scannerLive?.ActiveOrExposedSessionCount ?? 0;
                        var flattenedScanners = Math.Max(0, activeScannersBefore - remainingActiveScanners);
                        return WriteJson(new
                        {
                            risk = riskAlerts.GetRiskStatus(),
                            flatten = new
                            {
                                canceledOpenOrders = 0,
                                flattenOrders = 0,
                            },
                            flattenedScanners,
                        });
                    }

                    return WriteJson(new
                    {
                        risk = riskAlerts.GetRiskStatus(),
                        flatten = new
                        {
                            canceledOpenOrders = flatten.CanceledOpenOrders,
                            flattenOrders = flatten.FlattenOrders.Count,
                        },
                    });
                }
                catch (Exception ex)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
                }
            });

            app.MapGet("/api/alerts/settings", () => WriteJson(riskAlerts.LoadAlertsDocument()));

            app.MapPut("/api/alerts/settings", async (HttpContext http, CancellationToken ct) =>
            {
                try
                {
                    var body = await JsonSerializer.DeserializeAsync<AlertNotificationDocument>(
                        http.Request.Body,
                        JsonOptions,
                        ct).ConfigureAwait(false) ?? new AlertNotificationDocument();
                    riskAlerts.SaveAlertsDocument(body);
                    return WriteJson(body);
                }
                catch (Exception ex)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
                }
            });

            app.MapPost("/api/alerts/test", () =>
            {
                try
                {
                    riskAlerts.PublishTestAlert();
                    return Results.Ok();
                }
                catch (Exception ex)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
                }
            });
        }

        app.MapPut("/api/runtime/selected-account", async (HttpContext http, CancellationToken ct) =>
        {
            var body = await JsonSerializer.DeserializeAsync<SelectedAccountRequest>(http.Request.Body, JsonOptions, ct)
                .ConfigureAwait(false);
            runtime.SetSelectedAccount(body?.AccountId);
            return Results.Ok();
        });

        app.MapPost("/api/runtime/demo/start", async (CancellationToken ct) =>
        {
            try
            {
                await runtime.StartDemoAsync(ct).ConfigureAwait(false);
                return WriteJson(runtime.GetStatus());
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/runtime/live/start", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var useSample = false;
                if (http.Request.ContentLength is > 0)
                {
                    var body = await JsonSerializer.DeserializeAsync<LiveStartRequest>(http.Request.Body, JsonOptions, ct)
                        .ConfigureAwait(false);
                    useSample = body?.UseSamplePaths == true;
                }

                await runtime.StartLiveAsync(useSample, ct).ConfigureAwait(false);
                return WriteJson(runtime.GetStatus());
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/runtime/live/stop", async (CancellationToken ct) =>
        {
            try
            {
                await runtime.StopAsync(ct).ConfigureAwait(false);
                return WriteJson(runtime.GetStatus());
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/runtime/stop", async (CancellationToken ct) =>
        {
            try
            {
                await runtime.StopAsync(ct).ConfigureAwait(false);
                return WriteJson(runtime.GetStatus());
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/runtime/live/test-connection", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var body = await JsonSerializer.DeserializeAsync<TestConnectionRequest>(http.Request.Body, JsonOptions, ct)
                    .ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(body?.ConnectionRef))
                {
                    return Results.BadRequest("connectionRef is required.");
                }

                var payload = await runtime.TestConnectionAsync(body.ConnectionRef, ct).ConfigureAwait(false);
                return WriteJson(payload);
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        var brokerProfiles = _desktop.BrokerProfiles;
        var symbolMappings = _desktop.SymbolMappings;
        if (brokerProfiles is not null)
        {
            app.MapGet("/api/broker-profiles/adapters", () => WriteJson(new { adapters = brokerProfiles.RegisteredAdapterTypes() }));

            app.MapGet("/api/broker-profiles", () => WriteJson(new { profiles = brokerProfiles.ListStatuses() }));

            app.MapPost("/api/broker-profiles", async (HttpContext http, CancellationToken ct) =>
            {
                _ = ct;
                try
                {
                    using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: ct).ConfigureAwait(false);
                    var adapterKind = doc.RootElement.GetProperty("adapterKind").GetString();
                    var displayName = doc.RootElement.GetProperty("displayName").GetString();
                    if (string.IsNullOrWhiteSpace(adapterKind) || string.IsNullOrWhiteSpace(displayName))
                    {
                        return Results.BadRequest("adapterKind and displayName are required.");
                    }

                    var created = brokerProfiles.AddProfile(adapterKind, displayName);
                    return WriteJson(created);
                }
                catch (Exception ex)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
                }
            });

            app.MapPut("/api/broker-profiles/{profileId}/rename", async (string profileId, HttpContext http, CancellationToken ct) =>
            {
                _ = ct;
                try
                {
                    using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: ct).ConfigureAwait(false);
                    var displayName = doc.RootElement.GetProperty("displayName").GetString();
                    if (string.IsNullOrWhiteSpace(displayName))
                    {
                        return Results.BadRequest("displayName is required.");
                    }

                    return WriteJson(brokerProfiles.RenameProfile(profileId, displayName));
                }
                catch (Exception ex)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
                }
            });

            app.MapPut("/api/broker-profiles/{profileId}/enabled", async (string profileId, HttpContext http, CancellationToken ct) =>
            {
                try
                {
                    using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: ct).ConfigureAwait(false);
                    var enabled = doc.RootElement.GetProperty("enabled").GetBoolean();
                    await runtime.EnableBrokerProfileAsync(profileId, enabled, ct).ConfigureAwait(false);
                    return WriteJson(brokerProfiles.ListStatuses().First(p => p.ProfileId == profileId));
                }
                catch (Exception ex)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
                }
            });

            app.MapPost("/api/broker-profiles/{profileId}/connect", async (string profileId, CancellationToken ct) =>
            {
                try
                {
                    await runtime.ConnectBrokerProfileAsync(profileId, ct).ConfigureAwait(false);
                    return WriteJson(brokerProfiles.ListStatuses().First(p => p.ProfileId == profileId));
                }
                catch (Exception ex)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
                }
            });

            app.MapPost("/api/broker-profiles/{profileId}/disconnect", async (string profileId, CancellationToken ct) =>
            {
                try
                {
                    await runtime.DisconnectBrokerProfileAsync(profileId, ct).ConfigureAwait(false);
                    return WriteJson(brokerProfiles.ListStatuses().First(p => p.ProfileId == profileId));
                }
                catch (Exception ex)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
                }
            });

            app.MapDelete("/api/broker-profiles/{profileId}", async (string profileId, CancellationToken ct) =>
            {
                try
                {
                    await runtime.DisconnectBrokerProfileAsync(profileId, ct).ConfigureAwait(false);
                    brokerProfiles.RemoveProfile(profileId);
                    return Results.Ok();
                }
                catch (Exception ex)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
                }
            });

            app.MapGet("/api/broker-profiles/{profileId}/editor", (string profileId) =>
            {
                try
                {
                    var entry = brokerProfiles.GetProfile(profileId);
                    object payload = string.Equals(entry.AdapterKind, BrokerAdapterKinds.PaperTrader, StringComparison.Ordinal)
                        ? brokerProfiles.ReadPaperEditorPayload(profileId)
                        : brokerProfiles.ReadFubonEditorPayload(profileId);
                    return WriteJson(payload);
                }
                catch (Exception ex)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
                }
            });

            app.MapPut("/api/broker-profiles/{profileId}/editor/fubon", async (string profileId, HttpContext http, CancellationToken ct) =>
            {
                try
                {
                    using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: ct).ConfigureAwait(false);
                    var root = doc.RootElement;
                    var displayName = root.TryGetProperty("displayName", out var dn) ? dn.GetString() : null;
                    var broker = root.GetProperty("broker");
                    JsonElement? secrets = root.TryGetProperty("secrets", out var sec) ? sec : null;
                    brokerProfiles.SaveFubonEditor(profileId, displayName, broker, secrets);
                    return WriteJson(brokerProfiles.ReadFubonEditorPayload(profileId));
                }
                catch (Exception ex)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
                }
            });

            app.MapPut("/api/broker-profiles/{profileId}/editor/paper", async (string profileId, HttpContext http, CancellationToken ct) =>
            {
                _ = ct;
                try
                {
                    using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: ct).ConfigureAwait(false);
                    var root = doc.RootElement;
                    var displayName = root.TryGetProperty("displayName", out var dn) ? dn.GetString() : null;
                    var balance = root.TryGetProperty("paperInitialBalance", out var bal) ? bal.GetString() : null;
                    brokerProfiles.SavePaperEditor(profileId, displayName, balance);
                    return WriteJson(brokerProfiles.ReadPaperEditorPayload(profileId));
                }
                catch (Exception ex)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
                }
            });

            app.MapPost("/api/broker-profiles/{profileId}/test-connection", async (string profileId, CancellationToken ct) =>
            {
                try
                {
                    var entry = brokerProfiles.GetProfile(profileId);
                    if (!string.Equals(entry.AdapterKind, BrokerAdapterKinds.FubonNeo, StringComparison.Ordinal))
                    {
                        return Results.BadRequest("Connection test is only available for Fubon Neo profiles.");
                    }

                    var connectionRef = ReadBrokerConnectionRef(settings.Layout.BrokersPath, entry.ClientId);
                    var payload = await runtime.TestConnectionAsync(profileId, connectionRef, ct).ConfigureAwait(false);
                    return WriteJson(payload);
                }
                catch (Exception ex)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
                }
            });
        }

        if (symbolMappings is not null && brokerProfiles is not null)
        {
            app.MapGet("/api/symbol-mappings", () =>
            {
                var profiles = brokerProfiles.ListStatuses();
                return WriteJson(new
                {
                    brokers = profiles.Select(
                        p => new
                        {
                            profileId = p.ProfileId,
                            displayName = p.DisplayName,
                            clientId = p.ClientId,
                            mappings = symbolMappings.GetMappingsForClient(p.ClientId),
                        }),
                });
            });

            app.MapPut("/api/symbol-mappings/{clientId}", async (string clientId, HttpContext http, CancellationToken ct) =>
            {
                _ = ct;
                try
                {
                    var body = await JsonSerializer.DeserializeAsync<List<SymbolMappingRow>>(http.Request.Body, JsonOptions, ct)
                        .ConfigureAwait(false) ?? [];
                    symbolMappings.ReplaceMappingsForClient(clientId, body);
                    return WriteJson(new { mappings = symbolMappings.GetMappingsForClient(clientId) });
                }
                catch (Exception ex)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
                }
            });

            app.MapDelete("/api/symbol-mappings/{clientId}", (string clientId) =>
            {
                symbolMappings.ClearMappingsForClient(clientId);
                return Results.Ok();
            });

            app.MapGet("/api/symbol-mappings/{clientId}/export", (string clientId) =>
            {
                var export = SymbolMappingStore.ExportForClient(symbolMappings.Snapshot(), clientId);
                return WriteJson(export);
            });

            app.MapPost("/api/symbol-mappings/{clientId}/import", async (string clientId, HttpContext http, CancellationToken ct) =>
            {
                try
                {
                    var payload = await JsonSerializer.DeserializeAsync<SymbolMappingExportDto>(http.Request.Body, JsonOptions, ct)
                        .ConfigureAwait(false)
                        ?? throw new InvalidOperationException("Import payload is required.");
                    symbolMappings.ImportForClient(clientId, payload);
                    return WriteJson(new { mappings = symbolMappings.GetMappingsForClient(clientId) });
                }
                catch (Exception ex)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
                }
            });
        }

        app.MapPost("/api/backtest/run", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                JsonElement? profile = null;
                if (http.Request.ContentLength is > 0)
                {
                    using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: ct).ConfigureAwait(false);
                    profile = doc.RootElement.Clone();
                }

                var result = await runtime.RunBacktestAsync(profile, ct).ConfigureAwait(false);
                return WriteJson(result);
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapGet("/api/backtest/status", () => WriteJson(runtime.GetBacktestStatus()));
        var strategiesDirectory = Path.Combine(settings.Layout.RepoRoot, "strategies");
        var strategyCatalog = _desktop.StrategyCatalog ?? new StrategyCatalog(new RoslynStrategyLoader(strategiesDirectory));
        strategyCatalog.Refresh();
        var catalogOptions = CatalogImportApplicationService.LoadCatalogOptions(
            settings.Layout.CatalogPath,
            settings.Layout.RepoRoot);
        var parquetCatalog = new ParquetDataCatalog(catalogOptions);
        var chartStrategies = new ChartStrategyService(
            settings,
            settings.Layout.RepoRoot,
            parquetCatalog,
            strategyCatalog,
            _trade,
            _symbolSettings);
        var strategyScripts = new ChartStrategyScriptService(strategiesDirectory, strategyCatalog);
        var chartStrategyOptimization = new ChartStrategyOptimizationService(chartStrategies, strategyCatalog, parquetCatalog);
        var chartPortfolioBacktest = new ChartPortfolioBacktestService(
            strategyCatalog,
            parquetCatalog,
            _symbolSettings,
            settings.Layout.RepoRoot);
        var optimizerPresets = new StrategyOptimizerPresetService(settings);
        ChartStrategyLiveService? chartStrategyLive = null;
        if (_desktop is not null)
        {
            chartStrategyLive = new ChartStrategyLiveService(
                runtime.Trading,
                strategyCatalog,
                parquetCatalog,
                chartStrategies,
                settings.ResolveInstrumentsPath(),
                Path.Combine(settings.Layout.RepoRoot, "config"),
                _symbolSettings,
                _desktop.SymbolMappings);
        }

        app.MapGet("/api/chart/strategies", () => WriteJson(chartStrategies.GetBootstrapPayload()));

        app.MapPut("/api/chart/strategies", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var body = await JsonSerializer.DeserializeAsync<ChartStrategyListDocument>(http.Request.Body, JsonOptions, ct)
                    .ConfigureAwait(false)
                    ?? new ChartStrategyListDocument();
                if (chartStrategyLive is not null)
                {
                    var previous = chartStrategies.LoadDocument();
                    body = await chartStrategyLive.TryEnableLiveBeforeSaveAsync(previous, body, ct).ConfigureAwait(false);
                    var saved = await chartStrategyLive.ApplyPutAsync(previous, body, ct).ConfigureAwait(false);
                    return WriteJson(saved);
                }

                var savedWithoutLive = chartStrategies.SaveDocument(body);
                return WriteJson(savedWithoutLive);
            }
            catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or JsonException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapGet("/api/chart/strategies/live/status", () =>
        {
            if (chartStrategyLive is null)
            {
                return WriteJson(new { entries = Array.Empty<object>() });
            }

            var statuses = chartStrategyLive.GetAllStatuses()
                .Select(pair => new
                {
                    entryId = pair.Key,
                    state = pair.Value.State.ToString(),
                    error = pair.Value.Error,
                    warning = pair.Value.Warning,
                    virtualPosition = new
                    {
                        netQuantity = pair.Value.VirtualNetQuantity,
                        avgEntryPrice = pair.Value.VirtualAvgEntryPrice,
                    },
                    strategyPosition = new
                    {
                        netQuantity = pair.Value.StrategyNetQuantity,
                        entryPrice = pair.Value.StrategyEntryPrice,
                    },
                });
            return WriteJson(new { entries = statuses });
        });

        app.MapPost("/api/chart/strategies/{entryId}/live/start", async (string entryId, CancellationToken ct) =>
        {
            if (chartStrategyLive is null)
            {
                return Results.Problem("Desktop runtime is required.", statusCode: StatusCodes.Status400BadRequest);
            }

            try
            {
                var status = await chartStrategyLive.StartAsync(entryId, ct).ConfigureAwait(false);
                _runtimeLogs.LogStrategy(
                    RuntimeLogLevel.Info,
                    "StrategyLive",
                    $"Live strategy started ({entryId}).",
                    new { state = status.State.ToString(), status.Error });
                return WriteJson(new
                {
                    entryId,
                    state = status.State.ToString(),
                    error = status.Error,
                    virtualPosition = new { netQuantity = status.VirtualNetQuantity, avgEntryPrice = status.VirtualAvgEntryPrice },
                });
            }
            catch (Exception ex)
            {
                _runtimeLogs.LogStrategy(RuntimeLogLevel.Error, "StrategyLive", ex.Message, new { entryId });
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/chart/strategies/{entryId}/live/stop", async (string entryId) =>
        {
            if (chartStrategyLive is null)
            {
                return Results.Problem("Desktop runtime is required.", statusCode: StatusCodes.Status400BadRequest);
            }

            await chartStrategyLive.StopAsync(entryId).ConfigureAwait(false);
            _runtimeLogs.LogStrategy(RuntimeLogLevel.Info, "StrategyLive", $"Live strategy stopped ({entryId}).");
            return WriteJson(new { entryId, state = "stopped" });
        });

        app.MapPost("/api/chart/strategies/{entryId}/backtest", async (string entryId, CancellationToken ct) =>
        {
            try
            {
                _runtimeLogs.LogStrategy(RuntimeLogLevel.Info, "Backtest", $"Backtest started ({entryId}).");
                var payload = await chartStrategies.RunBacktestForEntryAsync(entryId, ct).ConfigureAwait(false);
                _runtimeLogs.LogStrategy(RuntimeLogLevel.Info, "Backtest", $"Backtest completed ({entryId}).");
                return WriteJson(payload);
            }
            catch (Exception ex)
            {
                _runtimeLogs.LogStrategy(RuntimeLogLevel.Error, "Backtest", ex.Message, new { entryId });
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapGet("/api/chart/strategies/{entryId}/report", async (string entryId, CancellationToken ct) =>
        {
            try
            {
                var report = await chartStrategies.GetBacktestReportForEntryAsync(entryId, ct).ConfigureAwait(false);
                return WriteJson(new { entryId, report });
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapGet("/api/chart/strategies/{entryId}/optimization/report", (string entryId) =>
        {
            try
            {
                var report = chartStrategies.GetOptimizationReportForEntry(entryId)
                    ?? throw new InvalidOperationException("No optimization report is cached for this strategy.");
                return WriteJson(new { entryId, report });
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapGet("/api/chart/strategies/{entryId}/signals", async (string entryId, CancellationToken ct) =>
        {
            try
            {
                var points = await chartStrategies.GetSignalsForEntryAsync(entryId, ct).ConfigureAwait(false);
                return WriteJson(new { entryId, tradePoints = points });
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/chart/strategies/{entryId}/optimize", async (string entryId, HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var body = await JsonSerializer.DeserializeAsync<ChartStrategyOptimizeApiRequest>(http.Request.Body, JsonOptions, ct)
                    .ConfigureAwait(false)
                    ?? new ChartStrategyOptimizeApiRequest();
                var payload = await chartStrategyOptimization.OptimizeEntryAsync(entryId, body, ct).ConfigureAwait(false);
                return WriteJson(payload);
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/strategies/portfolio-backtest", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var body = await JsonSerializer.DeserializeAsync<ChartPortfolioBacktestApiRequest>(http.Request.Body, JsonOptions, ct)
                    .ConfigureAwait(false)
                    ?? new ChartPortfolioBacktestApiRequest();
                var report = await chartPortfolioBacktest.RunAsync(body, ct).ConfigureAwait(false);
                return WriteJson(report);
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapGet("/api/strategies/optimizer/presets", () => WriteJson(optimizerPresets.Load()));

        app.MapPost("/api/strategies/optimizer/presets", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var preset = await JsonSerializer.DeserializeAsync<OptimizerParameterPreset>(http.Request.Body, JsonOptions, ct)
                    .ConfigureAwait(false)
                    ?? throw new InvalidOperationException("Preset body is required.");
                return WriteJson(optimizerPresets.Upsert(preset));
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapDelete("/api/strategies/optimizer/presets/{name}", (string name) =>
        {
            try
            {
                return WriteJson(optimizerPresets.Delete(name));
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapGet("/api/chart/strategies/scripts", () => WriteJson(strategyScripts.ListScripts()));

        app.MapGet("/api/chart/strategies/scripts/{fileName}", (string fileName) =>
        {
            try
            {
                return WriteJson(strategyScripts.ReadScript(fileName));
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/chart/strategies/scripts", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: ct).ConfigureAwait(false);
                var root = doc.RootElement;
                var fileName = root.GetProperty("fileName").GetString() ?? "strategy.cs";
                var source = root.GetProperty("source").GetString() ?? string.Empty;
                var save = root.TryGetProperty("save", out var saveEl) && saveEl.ValueKind == JsonValueKind.True;
                return WriteJson(save ? strategyScripts.SaveScript(fileName, source) : strategyScripts.CompilePaste(fileName, source));
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/chart/strategies/scripts/upload", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                if (!http.Request.HasFormContentType)
                {
                    return Results.BadRequest("multipart form required.");
                }

                var form = await http.Request.ReadFormAsync(ct).ConfigureAwait(false);
                var file = form.Files.FirstOrDefault();
                if (file is null)
                {
                    return Results.BadRequest("file is required.");
                }

                await using var stream = file.OpenReadStream();
                var payload = await strategyScripts.UploadAsync(file.FileName, stream, ct).ConfigureAwait(false);
                return WriteJson(payload);
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapDelete("/api/chart/strategies/scripts/{fileName}", (string fileName) =>
            WriteJson(strategyScripts.Delete(fileName)));

        app.MapGet("/api/catalog/import-profiles", () => WriteJson(new { profiles = runtime.ListImportProfiles() }));

        app.MapPost("/api/catalog/import", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: ct).ConfigureAwait(false);
                var result = await runtime.ImportCatalogAsync(doc.RootElement, ct).ConfigureAwait(false);
                return WriteJson(result);
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        MapMarketDataApi(app);

        app.MapPost("/api/dialog/open-file", async (HttpContext http, CancellationToken ct) =>
        {
            var body = await JsonSerializer.DeserializeAsync<OpenFileDialogRequest>(http.Request.Body, JsonOptions, ct)
                .ConfigureAwait(false);
            var path = string.Equals(body?.Kind, "folder", StringComparison.OrdinalIgnoreCase)
                ? dialog.OpenFolder(body?.Title)
                : dialog.OpenFile(body?.Title, body?.Filter);
            return WriteJson(new { path });
        });
    }

    private ChartMarketDepthDto? ResolveDepth(string symbol)
    {
        var direct = _marketDepth.TryGet(symbol);
        if (direct is not null)
        {
            return direct;
        }

        if (_symbolSettings is not null)
        {
            try
            {
                var brokerId = SymbolSettingsExecutionHelper.TryResolveMarketDataInstrumentId(
                    _symbolSettings,
                    symbol,
                    DateTimeOffset.UtcNow,
                    _desktop?.MarketData?.Catalog);
                if (!string.IsNullOrWhiteSpace(brokerId))
                {
                    var mapped = _marketDepth.TryGet(brokerId);
                    if (mapped is not null)
                    {
                        return mapped;
                    }
                }
            }
            catch (InvalidOperationException)
            {
            }
        }

        var kernel = _desktop?.Runtime?.Trading.TryGetActiveKernel();
        var quote = kernel?.MarketData.GetLastQuote(new InstrumentId(symbol));
        if (quote is not null)
        {
            var mid = (quote.BidPrice.Value + quote.AskPrice.Value) / 2m;
            return new ChartMarketDepthDto(
                mid,
                [new ChartMarketDepthLevelDto(quote.BidPrice.Value, quote.BidSize.Value)],
                [new ChartMarketDepthLevelDto(quote.AskPrice.Value, quote.AskSize.Value)],
                quote.ReceiveTimestamp.Value / 1_000_000_000L);
        }

        var bar = kernel?.MarketData.GetLastBar(new InstrumentId(symbol), BarAggregation.OneMinute);
        if (bar is not null)
        {
            var close = bar.Close.Value;
            return new ChartMarketDepthDto(close, [], [], bar.EndTimestamp.Value / 1_000_000_000L);
        }

        return null;
    }

    private async Task EnsureDepthSubscriptionAsync(string symbol, string exchange, string session, CancellationToken ct)
    {
        _ = exchange;
        var marketData = _desktop?.MarketData;
        if (marketData is null || !marketData.IsQuoteSessionActive)
        {
            return;
        }

        try
        {
            var brokerId = _symbolSettings is null
                ? null
                : SymbolSettingsExecutionHelper.TryResolveMarketDataInstrumentId(
                    _symbolSettings,
                    symbol,
                    DateTimeOffset.UtcNow,
                    _desktop?.MarketData?.Catalog);
            var slot = _symbolSettings?.TryResolveLiveQuotePersistenceSlot(
                symbol,
                DateTimeOffset.UtcNow,
                _desktop?.MarketData?.Catalog);
            await marketData.SubscribeAsync(
                symbol,
                session,
                brokerId,
                slot?.StorageSourceId,
                slot?.SymbolCode,
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
        }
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
        _scannerLive?.Dispose();
        if (_desktop?.MarketData is not null)
        {
            await _desktop.MarketData.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void MapScannerApi(WebApplication app)
    {
        var scanner = _scannerLive;
        if (scanner is null)
        {
            return;
        }

        app.MapGet("/api/scanner/bootstrap", () => WriteJson(scanner.GetBootstrap()));

        app.MapPost("/api/scanner/budget", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var spec = await JsonSerializer.DeserializeAsync<ScannerUniverseSpec>(
                    http.Request.Body,
                    JsonOptions,
                    ct).ConfigureAwait(false) ?? new ScannerUniverseSpec();
                return WriteJson(scanner.EstimateSubscriptionBudget(spec));
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/scanner/entries", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var entry = await JsonSerializer.DeserializeAsync<ScannerStrategyEntry>(
                    http.Request.Body,
                    JsonOptions,
                    ct).ConfigureAwait(false);
                if (entry is null)
                {
                    return Results.BadRequest("Scanner strategy entry body is required.");
                }

                var saved = await scanner.SaveEntryAsync(entry, ct).ConfigureAwait(false);
                return WriteJson(saved);
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPut("/api/scanner/entries/{id}", async (string id, HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var entry = await JsonSerializer.DeserializeAsync<ScannerStrategyEntry>(
                    http.Request.Body,
                    JsonOptions,
                    ct).ConfigureAwait(false);
                if (entry is null)
                {
                    return Results.BadRequest("Scanner strategy entry body is required.");
                }

                entry.Id = id;
                var saved = await scanner.SaveEntryAsync(entry, ct).ConfigureAwait(false);
                return WriteJson(saved);
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapDelete("/api/scanner/entries/{id}", async (string id, CancellationToken ct) =>
        {
            var deleted = await scanner.DeleteEntryAsync(id, ct).ConfigureAwait(false);
            if (!deleted)
            {
                return Results.Problem($"Scanner strategy entry '{id}' was not found.", statusCode: StatusCodes.Status404NotFound);
            }

            return WriteJson(new { deleted = true, id });
        });

        app.MapPost("/api/scanner/entries/{id}/start", async (string id, CancellationToken ct) =>
        {
            try
            {
                var snapshot = await scanner.StartEntryAsync(id, ct).ConfigureAwait(false);
                return WriteJson(snapshot);
            }
            catch (KeyNotFoundException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status404NotFound);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status409Conflict);
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/scanner/entries/{id}/stop", async (string id, CancellationToken ct) =>
        {
            try
            {
                var snapshot = await scanner.StopEntryAsync(id, ct).ConfigureAwait(false);
                return WriteJson(snapshot);
            }
            catch (KeyNotFoundException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status404NotFound);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/scanner/entries/{id}/flatten", async (string id, CancellationToken ct) =>
        {
            try
            {
                var snapshot = await scanner.FlattenEntryAsync(id, ct).ConfigureAwait(false);
                return WriteJson(snapshot);
            }
            catch (KeyNotFoundException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status404NotFound);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapGet("/api/scanner/entries/{id}/snapshot", (string id) =>
        {
            try
            {
                return WriteJson(scanner.GetSnapshot(id));
            }
            catch (KeyNotFoundException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status404NotFound);
            }
        });

        IResult HandleSymbolDetail(string id, string rawSymbol)
        {
            try
            {
                var decoded = Uri.UnescapeDataString(rawSymbol);
                var detail = scanner.GetSymbolDetail(id, decoded);
                if (detail is null)
                {
                    return Results.Problem(
                        $"Symbol '{decoded}' was not found in scanner entry '{id}'.",
                        statusCode: StatusCodes.Status404NotFound);
                }

                return WriteJson(detail);
            }
            catch (KeyNotFoundException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status404NotFound);
            }
        }

        app.MapGet(
            "/api/scanner/entries/{id}/symbols/{symbol}/detail",
            (string id, string symbol) => HandleSymbolDetail(id, symbol));
        app.MapGet(
            "/api/scanner/entries/{id}/symbols/{near}/{far}/detail",
            (string id, string near, string far) => HandleSymbolDetail(id, $"{near}/{far}"));

        app.MapGet("/api/scanner/entries/{id}/stream", async (string id, HttpContext http, CancellationToken ct) =>
        {
            try
            {
                _ = scanner.GetSnapshot(id);
            }
            catch (KeyNotFoundException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status404NotFound);
            }

            http.Response.Headers.ContentType = "text/event-stream";
            http.Response.Headers.CacheControl = "no-cache";
            http.Response.Headers["X-Accel-Buffering"] = "no";
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, app.Lifetime.ApplicationStopping);
            var streamCt = linked.Token;
            await http.Response.StartAsync(streamCt).ConfigureAwait(false);

            try
            {
                await foreach (var patch in scanner.SubscribeStream(id, streamCt).ConfigureAwait(false))
                {
                    var json = JsonSerializer.Serialize(patch, JsonOptions);
                    await http.Response.WriteAsync($"data: {json}\n\n", streamCt).ConfigureAwait(false);
                    await http.Response.Body.FlushAsync(streamCt).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException)
            {
            }

            return Results.Empty;
        });
    }

    private void MapMarketDataApi(WebApplication app)
    {
        var marketData = _desktop?.MarketData;
        var runtime = _desktop?.Runtime;
        if (marketData is null || runtime is null)
        {
            return;
        }

        app.MapGet("/api/marketdata/status", () => WriteJson(marketData.GetSessionStatus()));

        app.MapPost("/api/marketdata/session/start", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var body = await JsonSerializer.DeserializeAsync<QuoteSessionStartRequest>(http.Request.Body, JsonOptions, ct)
                    .ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(body?.ConnectionRef))
                {
                    return Results.BadRequest("connectionRef is required.");
                }

                var options = runtime.BuildQuoteConnection(body.ConnectionRef);
                await marketData.StartQuoteSessionAsync(options, ct).ConfigureAwait(false);
                return WriteJson(marketData.GetSessionStatus());
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/marketdata/session/stop", async (CancellationToken ct) =>
        {
            try
            {
                await marketData.StopQuoteSessionAsync(ct).ConfigureAwait(false);
                return WriteJson(marketData.GetSessionStatus());
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapGet("/api/instruments/remote", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var assetClass = http.Request.Query["assetClass"].ToString();
                var query = http.Request.Query["q"].ToString();
                var rows = await marketData.ListRemoteAsync(assetClass, query, ct).ConfigureAwait(false);
                return WriteJson(new { instruments = rows });
            }
            catch (Exception ex)
            {
                return QuoteFailure(ex);
            }
        });

        app.MapGet("/api/instruments/local", () => WriteJson(new { instruments = marketData.ListLocal() }));

        app.MapPost("/api/instruments/adopt", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var entry = await JsonSerializer.DeserializeAsync<QuantTrading.Adapters.Fubon.FubonDirectoryEntry>(
                    http.Request.Body,
                    JsonOptions,
                    ct).ConfigureAwait(false);
                if (entry is null)
                {
                    return Results.BadRequest();
                }

                return WriteJson(marketData.Adopt(entry));
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapGet("/api/marketdata/coverage", (HttpContext http) =>
        {
            var instrumentId = http.Request.Query["instrumentId"].ToString();
            var kind = http.Request.Query["kind"].ToString();
            if (string.IsNullOrWhiteSpace(instrumentId) || string.IsNullOrWhiteSpace(kind))
            {
                return Results.BadRequest("instrumentId and kind are required.");
            }

            return WriteJson(marketData.GetCoverage(instrumentId, kind));
        });

        app.MapPost("/api/marketdata/backfill", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var request = await JsonSerializer.DeserializeAsync<QuantTrading.Application.BackfillRequest>(
                    http.Request.Body,
                    JsonOptions,
                    ct).ConfigureAwait(false);
                if (request is null)
                {
                    return Results.BadRequest();
                }

                _runtimeLogs.LogSystem(
                    RuntimeLogLevel.Info,
                    "Backfill",
                    $"Backfill started for {request.InstrumentId}.",
                    new { request.Kind, request.Session });

                if (_symbolSettings?.TryGet(request.InstrumentId ?? string.Empty) is { IsContinuous: true } continuousDef)
                {
                    var summary = await ContinuousFuturesHistoryService.BackfillContinuousAsync(
                        marketData,
                        _symbolSettings.CreateContinuousResolver(),
                        continuousDef,
                        request,
                        ct,
                        symbolSettings: _symbolSettings).ConfigureAwait(false);
                    _runtimeLogs.LogSystem(
                        RuntimeLogLevel.Info,
                        "Backfill",
                        $"Continuous backfill completed for {request.InstrumentId}.",
                        summary);
                    return WriteJson(summary);
                }

                if (MarketDataBackfillSessions.IsAllSessions(request.Session))
                {
                    var multi = await marketData.BackfillAllRequestedSessionsAsync(request, ct).ConfigureAwait(false);
                    _runtimeLogs.LogSystem(
                        RuntimeLogLevel.Info,
                        "Backfill",
                        $"Multi-session backfill completed for {request.InstrumentId}.");
                    return WriteJson(multi);
                }

                var status = await marketData.BackfillAsync(request, ct).ConfigureAwait(false);
                _runtimeLogs.LogSystem(
                    RuntimeLogLevel.Info,
                    "Backfill",
                    $"Backfill completed for {request.InstrumentId}.",
                    status);
                return WriteJson(status);
            }
            catch (Exception ex)
            {
                _runtimeLogs.LogSystem(RuntimeLogLevel.Error, "Backfill", ex.Message);
                return QuoteFailure(ex);
            }
        });

        app.MapGet("/api/marketdata/backfill/status", () => WriteJson(marketData.GetBackfillStatus()));

        app.MapPost("/api/marketdata/import", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var request = await JsonSerializer.DeserializeAsync<MarketDataManualImportRequest>(
                    http.Request.Body,
                    JsonOptions,
                    ct).ConfigureAwait(false);
                if (request is null)
                {
                    return Results.BadRequest();
                }

                var profilesDir = CatalogImportApplicationService.DefaultImportProfilesDirectory(
                    _desktop!.Settings.Layout.RepoRoot);
                var result = await marketData.ImportManualAsync(request, profilesDir, ct).ConfigureAwait(false);
                return WriteJson(new
                {
                    succeeded = result.Succeeded,
                    acceptedRows = result.AcceptedRows,
                    rejectedRows = result.RejectedRows,
                    outputParquetPath = result.OutputParquetPath,
                    manifestVersion = result.DatasetManifestVersion,
                    issues = result.ValidationReport.Issues,
                });
            }
            catch (Exception ex)
            {
                _runtimeLogs.LogSystem(RuntimeLogLevel.Error, "MarketDataImport", ex.Message);
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/marketdata/taifex/previous-30-days", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var request = await JsonSerializer.DeserializeAsync<TaifexDailySalesImportRequest>(
                    http.Request.Body,
                    JsonOptions,
                    ct).ConfigureAwait(false);
                if (request is null)
                {
                    return Results.BadRequest();
                }

                var instrumentsPath = _desktop!.Settings.ResolveInstrumentsPath();
                var lookup = TaifexMarketDataSpecLookup.Load(instrumentsPath);
                var importer = new TaifexDailySalesImportService(
                    marketData.Catalog,
                    marketData.LocalCatalog,
                    lookup);
                var summary = await importer.ImportAsync(request, ct).ConfigureAwait(false);
                _runtimeLogs.LogSystem(
                    RuntimeLogLevel.Info,
                    "TaifexRpt",
                    summary.Message,
                    summary);
                return WriteJson(summary);
            }
            catch (TaifexCloudflareBlockedException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status403Forbidden);
            }
            catch (Exception ex)
            {
                _runtimeLogs.LogSystem(RuntimeLogLevel.Error, "TaifexRpt", ex.Message);
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        var slotAdmin = new MarketDataSlotAdminService(marketData.Catalog);

        app.MapGet("/api/marketdata/slot-summary", (HttpContext http) =>
        {
            var source = http.Request.Query["source"].ToString();
            var symbol = http.Request.Query["symbol"].ToString();
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(symbol))
            {
                return Results.BadRequest("source and symbol are required.");
            }

            return WriteJson(slotAdmin.SummarizeSlot(source, symbol));
        });

        app.MapGet("/api/marketdata/sources-status", () => WriteJson(slotAdmin.GetDataSourcesStatus()));

        app.MapGet("/api/marketdata/export", async (HttpContext http, CancellationToken ct) =>
        {
            var source = http.Request.Query["source"].ToString();
            var symbol = http.Request.Query["symbol"].ToString();
            var resolution = http.Request.Query["resolution"].ToString();
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(symbol) || string.IsNullOrWhiteSpace(resolution))
            {
                return Results.BadRequest("source, symbol, and resolution are required.");
            }

            var csv = await slotAdmin.ExportBarsCsvAsync(source, symbol, resolution, ct).ConfigureAwait(false);
            var fileName = $"{symbol}_{resolution}.csv";
            return Results.File(
                System.Text.Encoding.UTF8.GetBytes(csv),
                "text/csv",
                fileName);
        });

        app.MapDelete("/api/marketdata/data", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var source = http.Request.Query["source"].ToString();
                var symbol = http.Request.Query["symbol"].ToString();
                var kind = http.Request.Query["kind"].ToString();
                var resolution = http.Request.Query["resolution"].ToString();
                if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(symbol) || string.IsNullOrWhiteSpace(kind))
                {
                    return Results.BadRequest("source, symbol, and kind are required.");
                }

                await slotAdmin.DeleteSlotDataAsync(
                    source,
                    symbol,
                    kind,
                    string.IsNullOrWhiteSpace(resolution) ? null : resolution,
                    ct).ConfigureAwait(false);
                return Results.NoContent();
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/marketdata/subscribe", async (HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var body = await JsonSerializer.DeserializeAsync<QuoteSubscribeRequest>(http.Request.Body, JsonOptions, ct)
                    .ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(body?.InstrumentId) || string.IsNullOrWhiteSpace(body.Session))
                {
                    return Results.BadRequest("instrumentId and session are required.");
                }

                var brokerId = SymbolSettingsExecutionHelper.TryResolveMarketDataInstrumentId(
                    _symbolSettings,
                    body.InstrumentId,
                    DateTimeOffset.UtcNow,
                    _desktop?.MarketData?.Catalog);
                var slot = _symbolSettings?.TryResolveLiveQuotePersistenceSlot(
                    body.InstrumentId,
                    DateTimeOffset.UtcNow,
                    _desktop?.MarketData?.Catalog);
                await marketData.SubscribeAsync(
                    body.InstrumentId,
                    body.Session,
                    brokerId,
                    slot?.StorageSourceId,
                    slot?.SymbolCode,
                    ct).ConfigureAwait(false);
                return Results.Ok();
            }
            catch (Exception ex)
            {
                return QuoteFailure(ex);
            }
        });
    }

    private static IResult QuoteFailure(Exception ex)
    {
        if (ex is InvalidOperationException && ex.Message.Contains("Quote session is not connected", StringComparison.Ordinal))
        {
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status409Conflict);
        }

        return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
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

    private sealed class SelectedAccountRequest
    {
        public string? AccountId { get; init; }
    }

    private sealed class LiveStartRequest
    {
        public bool UseSamplePaths { get; init; }
    }

    private static string ReadBrokerConnectionRef(string brokersJsonPath, string clientId)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(brokersJsonPath));
        foreach (var broker in doc.RootElement.GetProperty("brokers").EnumerateArray())
        {
            if (!string.Equals(broker.GetProperty("clientId").GetString(), clientId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!broker.TryGetProperty("connectionRef", out var cref)
                || cref.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(cref.GetString()))
            {
                throw new InvalidOperationException($"Broker '{clientId}' requires connectionRef.");
            }

            return cref.GetString()!;
        }

        throw new InvalidOperationException($"Broker clientId '{clientId}' was not found.");
    }

    private sealed class TestConnectionRequest
    {
        public string? ConnectionRef { get; init; }
    }

    private sealed class OpenFileDialogRequest
    {
        public string? Title { get; init; }

        public string? Filter { get; init; }

        public string? Kind { get; init; }
    }

    private sealed class QuoteSessionStartRequest
    {
        public string? ConnectionRef { get; init; }
    }

    private sealed class QuoteSubscribeRequest
    {
        public string? InstrumentId { get; init; }

        public string? Session { get; init; }
    }
}