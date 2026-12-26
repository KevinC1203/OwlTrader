namespace QuantTrading.Adapters.Fubon;

using System.Net;
using FugleMarketData.QueryModels.FuOpt;
using FugleMarketData.QueryModels.FuOpt.Historical;
using FugleMarketData.QueryModels.FuOpt.Intraday;
using FugleMarketData.QueryModels.Stock.History;
using FugleMarketData.QueryModels.Stock.Intraday;
using FugleMarketData.WebsocketClient;
using FugleMarketData.WebsocketModels;
using QuantTrading.Domain;
using FuOptCandlesRequest = FugleMarketData.QueryModels.FuOpt.Intraday.CandlesRequest;
using FuOptProductsRequest = FugleMarketData.QueryModels.FuOpt.Intraday.ProductsRequest;
using FuOptTickersRequest = FugleMarketData.QueryModels.FuOpt.Intraday.TickersRequest;
using StockTickerRequest = FugleMarketData.QueryModels.Stock.Intraday.TickerRequest;
using StockHistoryCandlesRequest = FugleMarketData.QueryModels.Stock.History.HistoryCandlesRequest;
using StockTickersRequest = FugleMarketData.QueryModels.Stock.Intraday.TickersRequest;

public sealed class FubonNeoQuoteGateway : IFubonQuoteGateway
{
    private readonly FubonMinuteRateLimiter _historyLimiter = new(60);
    private readonly FubonMinuteRateLimiter _intradayLimiter = new(300);
    private readonly Dictionary<string, FubonDirectoryEntry> _known = new(StringComparer.Ordinal);
    private readonly List<(FubonDirectoryEntry Instrument, string Session)> _tradeSubscriptions = [];
    private readonly HashSet<(string InstrumentId, string Session, Action<TradeTick> Handler)> _tradeHandlerKeys = new();
    private readonly HashSet<(string InstrumentId, string Session)> _streamTradeSubscriptions = new();
    private readonly object _gate = new();
    private readonly FubonQuoteStreamWatchdog _watchdog = new();
    private readonly Action<IReadOnlyList<string>>? _onMarketDataReconnect;
    private readonly Action<string>? _onReconnectCircuitTripped;
    private readonly Action<FubonNeoDepthSnapshot>? _onDepthSnapshot;
    private FubonNeoSession? _session;
    private FugleWebsocketFutOptClient? _futWs;
    private FugleWebsocketStockClient? _stockWs;
    private readonly FubonTradeSubscriberHub _tradeSubscribers = new();
    private FubonNeoConnectionOptions? _connectionOptions;
    private Timer? _heartbeatTimer;
    private int _historyApiCalls;
    private int _subscriptions;

    public FubonNeoQuoteGateway(
        Action<IReadOnlyList<string>>? onMarketDataReconnect = null,
        Action<string>? onReconnectCircuitTripped = null,
        Action<FubonNeoDepthSnapshot>? onDepthSnapshot = null)
    {
        _onMarketDataReconnect = onMarketDataReconnect;
        _onReconnectCircuitTripped = onReconnectCircuitTripped;
        _onDepthSnapshot = onDepthSnapshot;
    }

    public bool IsConnected => _session is not null;

    public int HistoryApiCalls => _historyApiCalls;

    public async Task ConnectAsync(FubonNeoConnectionOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        await DisconnectAsync(cancellationToken).ConfigureAwait(false);
        var session = new FubonNeoSession(options);
        session.Connect();
        session.EnsureRealtime();
        var fut = session.Sdk.MarketData?.WebSocketClient?.FutureOption
            ?? throw new InvalidOperationException("Fubon futures WebSocket is unavailable after login.");
        var stock = session.Sdk.MarketData?.WebSocketClient?.Stock
            ?? throw new InvalidOperationException("Fubon stock WebSocket is unavailable after login.");
        fut.OnMessage = HandleFuturesMessage;
        stock.OnMessage = HandleStockMessage;
        await fut.Connect().ConfigureAwait(false);
        await stock.Connect().ConfigureAwait(false);
        _session = session;
        _futWs = fut;
        _stockWs = stock;
        _connectionOptions = options;
        _watchdog.ResetBackoff();
        _watchdog.OnMessageReceived();
        EnsureHeartbeatTimer();
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        if (_futWs is not null)
        {
            await _futWs.Disconnect().ConfigureAwait(false);
            _futWs = null;
        }

        if (_stockWs is not null)
        {
            await _stockWs.Disconnect().ConfigureAwait(false);
            _stockWs = null;
        }

        _session?.Dispose();
        _session = null;
        _connectionOptions = null;
        _subscriptions = 0;
        _tradeSubscribers.Clear();
        lock (_gate)
        {
            _tradeHandlerKeys.Clear();
            _streamTradeSubscriptions.Clear();
            _tradeSubscriptions.Clear();
        }

        _heartbeatTimer?.Dispose();
        _heartbeatTimer = null;
    }

    public async Task<IReadOnlyList<FubonDirectoryEntry>> ListDirectoryAsync(
        FubonQuoteAssetClass assetClass,
        CancellationToken cancellationToken)
    {
        var session = RequireSession();
        var rest = session.Sdk.MarketData?.RestClient
            ?? throw new InvalidOperationException("Fubon REST client is unavailable.");
        var rows = new List<FubonDirectoryEntry>();
        if (assetClass == FubonQuoteAssetClass.Stock)
        {
            foreach (var exchange in new[] { ExchangeType.TWSE, ExchangeType.TPEx })
            {
                await _intradayLimiter.WaitAsync(cancellationToken).ConfigureAwait(false);
                var response = await rest.Stock.Intraday.Tickers(
                    TickersType.Equity,
                    new StockTickersRequest { Exchange = exchange }).ConfigureAwait(false);
                var json = await ReadSuccessOrEmptyAsync(response, cancellationToken).ConfigureAwait(false);
                rows.AddRange(FubonHistoryJsonParser.ParseStockTickers(json, exchange.ToString()));
            }
        }
        else
        {
            var type = assetClass == FubonQuoteAssetClass.Option ? FutOptType.Option : FutOptType.Future;
            await _intradayLimiter.WaitAsync(cancellationToken).ConfigureAwait(false);
            var response = await rest.FutureOption.Intraday.Tickers(
                type,
                new FuOptTickersRequest { Exchange = FutOptExchangeType.TaiFex }).ConfigureAwait(false);
            var json = await ReadSuccessOrEmptyAsync(response, cancellationToken).ConfigureAwait(false);
            rows.AddRange(FubonHistoryJsonParser.ParseFutOptTickers(json, assetClass));
        }

        lock (_gate)
        {
            foreach (var row in rows)
            {
                _known[row.InstrumentId] = row;
            }
        }

        return rows;
    }

    public async Task<IReadOnlyList<FubonProductSpecEntry>> ListFutOptProductsAsync(
        FubonQuoteAssetClass assetClass,
        CancellationToken cancellationToken)
    {
        if (assetClass == FubonQuoteAssetClass.Stock)
        {
            return [];
        }

        var session = RequireSession();
        var rest = session.Sdk.MarketData?.RestClient
            ?? throw new InvalidOperationException("Fubon REST client is unavailable.");
        var type = assetClass == FubonQuoteAssetClass.Option ? FutOptType.Option : FutOptType.Future;
        await _intradayLimiter.WaitAsync(cancellationToken).ConfigureAwait(false);
        var response = await rest.FutureOption.Intraday.Products(
            type,
            new FuOptProductsRequest { Exchange = FutOptExchangeType.TaiFex }).ConfigureAwait(false);
        var json = await ReadSuccessOrEmptyAsync(response, cancellationToken).ConfigureAwait(false);
        return FubonSymbolSpecJsonParser.ParseFutOptProducts(json, assetClass);
    }

    public async Task<FubonSymbolTickerSnapshot?> TryGetTickerSnapshotAsync(
        string brokerSymbol,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brokerSymbol);
        var session = RequireSession();
        var rest = session.Sdk.MarketData?.RestClient
            ?? throw new InvalidOperationException("Fubon REST client is unavailable.");
        var symbol = brokerSymbol.Trim();
        if (IsLikelyStockSymbol(symbol))
        {
            await _intradayLimiter.WaitAsync(cancellationToken).ConfigureAwait(false);
            var response = await rest.Stock.Intraday.Ticker(symbol, new StockTickerRequest()).ConfigureAwait(false);
            var json = await ReadSuccessOrEmptyAsync(response, cancellationToken).ConfigureAwait(false);
            return FubonSymbolSpecJsonParser.ParseStockTicker(json, symbol, null);
        }

        await _intradayLimiter.WaitAsync(cancellationToken).ConfigureAwait(false);
        var futResponse = await rest.FutureOption.Intraday.Ticker(symbol, new TickerVolumeRequest()).ConfigureAwait(false);
        var futJson = await ReadSuccessOrEmptyAsync(futResponse, cancellationToken).ConfigureAwait(false);
        return FubonSymbolSpecJsonParser.ParseFutOptTicker(futJson, symbol);
    }

    public async Task<FubonHistoryResult<FubonHistoryBar>> GetHistoricalBarsAsync(
        FubonHistoryQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var session = RequireSession();
        var rest = session.Sdk.MarketData?.RestClient
            ?? throw new InvalidOperationException("Fubon REST client is unavailable.");
        await _historyLimiter.WaitAsync(cancellationToken).ConfigureAwait(false);
        Interlocked.Increment(ref _historyApiCalls);
        HttpResponseMessage response;
        if (query.Instrument.AssetClass == FubonQuoteAssetClass.Stock)
        {
            response = await rest.Stock.History.Candles(
                query.Instrument.BrokerSymbol,
                new StockHistoryCandlesRequest
                {
                    From = query.FromTaipei.ToDateTime(TimeOnly.MinValue),
                    To = query.ToTaipei.ToDateTime(TimeOnly.MinValue),
                    TimeFrame = query.Kind == "1d" ? HistoryTimeFrame.Day : HistoryTimeFrame.OneMin,
                    Sort = SortType.Asc,
                    Adjusted = false,
                }).ConfigureAwait(false);
        }
        else
        {
            var (product, contractMonth) = FubonFutOptSymbolCodec.NormalizeHistoricalMetadata(
                query.Instrument.BrokerSymbol,
                query.Instrument.AssetClass,
                query.Instrument.Product,
                query.Instrument.ContractMonth);
            if (string.IsNullOrWhiteSpace(contractMonth))
            {
                throw new InvalidOperationException(
                    $"Futures/option history requires contract month for {query.Instrument.BrokerSymbol}.");
            }

            var request = new HistoricalCandlesRequest
            {
                From = query.FromTaipei.ToDateTime(TimeOnly.MinValue),
                To = query.ToTaipei.ToDateTime(TimeOnly.MinValue),
                TimeFrame = query.Kind == "1d" ? HistoricalTimeFrame.Day : HistoricalTimeFrame.OneMin,
                ContractMonth = contractMonth,
                Sort = HistoricalSortType.Asc,
                Session = IsAfterHours(query.Session) ? TradeSession.AfterHours : null,
                StrikePrice = query.Instrument.StrikePrice,
                CallPut = ParseCallPut(query.Instrument.CallPut),
            };
            response = await rest.FutureOption.Historical.Candles(product, request).ConfigureAwait(false);
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            response.Dispose();
            return new FubonHistoryResult<FubonHistoryBar> { Rows = [], NotFound = true, ApiCalls = 1 };
        }

        var json = await ReadSuccessOrEmptyAsync(response, cancellationToken).ConfigureAwait(false);
        return new FubonHistoryResult<FubonHistoryBar>
        {
            Rows = FubonHistoryJsonParser.ParseCandles(json),
            ApiCalls = 1,
        };
    }

    public async Task<FubonHistoryResult<FubonHistoryBar>> GetIntradayBarsAsync(
        FubonDirectoryEntry instrument,
        string session,
        CancellationToken cancellationToken)
    {
        var sdk = RequireSession();
        var rest = sdk.Sdk.MarketData?.RestClient
            ?? throw new InvalidOperationException("Fubon REST client is unavailable.");
        await _intradayLimiter.WaitAsync(cancellationToken).ConfigureAwait(false);
        HttpResponseMessage response;
        if (instrument.AssetClass == FubonQuoteAssetClass.Stock)
        {
            response = await rest.Stock.Intraday.Candles(
                instrument.BrokerSymbol,
                new IntradayCandlesRequest(null, IntradayTimeFrame.OneMin)).ConfigureAwait(false);
        }
        else
        {
            response = await rest.FutureOption.Intraday.Candles(
                instrument.BrokerSymbol,
                new FuOptCandlesRequest(
                    IsAfterHours(session) ? TradeSession.AfterHours : null,
                    CandlesTimeFrame.OneMin)).ConfigureAwait(false);
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            response.Dispose();
            return new FubonHistoryResult<FubonHistoryBar> { Rows = [], NotFound = true, ApiCalls = 1 };
        }

        var json = await ReadSuccessOrEmptyAsync(response, cancellationToken).ConfigureAwait(false);
        return new FubonHistoryResult<FubonHistoryBar>
        {
            Rows = FubonHistoryJsonParser.ParseCandles(json),
            ApiCalls = 1,
        };
    }

    public async Task<FubonHistoryResult<FubonHistoryTick>> GetLatestSessionTicksAsync(
        FubonDirectoryEntry instrument,
        string session,
        CancellationToken cancellationToken)
    {
        var sdk = RequireSession();
        var rest = sdk.Sdk.MarketData?.RestClient
            ?? throw new InvalidOperationException("Fubon REST client is unavailable.");
        var rows = new List<FubonHistoryTick>();
        var offset = 0;
        var calls = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _intradayLimiter.WaitAsync(cancellationToken).ConfigureAwait(false);
            calls++;
            HttpResponseMessage response;
            if (instrument.AssetClass == FubonQuoteAssetClass.Stock)
            {
                response = await rest.Stock.Intraday.Trades(
                    instrument.BrokerSymbol,
                    new TradeRequest(null, offset, 500)).ConfigureAwait(false);
            }
            else
            {
                response = await rest.FutureOption.Intraday.Trades(
                    instrument.BrokerSymbol,
                    new TradesRequest
                    {
                        Session = IsAfterHours(session) ? TradeSession.AfterHours : null,
                        Offset = offset,
                        Limit = 500,
                        IsTrial = false,
                    }).ConfigureAwait(false);
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                response.Dispose();
                return new FubonHistoryResult<FubonHistoryTick> { Rows = [], NotFound = true, ApiCalls = calls };
            }

            var json = await ReadSuccessOrEmptyAsync(response, cancellationToken).ConfigureAwait(false);
            var page = FubonHistoryJsonParser.ParseTrades(json);
            rows.AddRange(page);
            if (page.Count < 500)
            {
                break;
            }

            offset += 500;
        }

        rows = FubonFutOptSymbolCodec.SortTradesChronologically(rows).ToList();
        return new FubonHistoryResult<FubonHistoryTick> { Rows = rows, ApiCalls = calls };
    }

    public async Task SubscribeTradesAsync(
        FubonDirectoryEntry instrument,
        string session,
        Action<TradeTick> onTrade,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(onTrade);
        cancellationToken.ThrowIfCancellationRequested();
        var handlerKey = (instrument.InstrumentId, session, onTrade);
        lock (_gate)
        {
            if (!_tradeHandlerKeys.Add(handlerKey))
            {
                return;
            }
        }

        if (_subscriptions >= 300)
        {
            throw new InvalidOperationException("Quote subscription limit of 300 has been reached.");
        }

        _tradeSubscribers.Subscribe(onTrade);
        lock (_gate)
        {
            _known[instrument.InstrumentId] = instrument;
        }

        var streamKey = (instrument.InstrumentId, session);
        var subscribeStream = false;
        lock (_gate)
        {
            subscribeStream = _streamTradeSubscriptions.Add(streamKey);
        }

        if (subscribeStream)
        {
            if (instrument.AssetClass == FubonQuoteAssetClass.Stock)
            {
                var ws = _stockWs ?? throw new InvalidOperationException("Stock quote session is not connected.");
                await ws.Subscribe(StockChannel.Trades, instrument.BrokerSymbol).ConfigureAwait(false);
            }
            else
            {
                var ws = _futWs ?? throw new InvalidOperationException("Futures quote session is not connected.");
                var futParams = new FutureOptionParams
                {
                    Symbol = instrument.BrokerSymbol,
                    AfterHours = IsAfterHours(session),
                };
                await ws.Subscribe(FutureOptionChannel.Trades, futParams).ConfigureAwait(false);
                await ws.Subscribe(FutureOptionChannel.Books, futParams).ConfigureAwait(false);
            }
        }

        lock (_gate)
        {
            _tradeSubscriptions.Add((instrument, session));
        }

        _subscriptions++;
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync(CancellationToken.None).ConfigureAwait(false);

    private void HandleFuturesMessage(string message)
    {
        HandleTradeMessage(message);
        if (_onDepthSnapshot is not null
            && FubonNeoBooksMessageParser.TryParseDepthSnapshot(
                message,
                specifications: null,
                () => new UtcNanoseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L),
                out var depth)
            && depth is not null)
        {
            _onDepthSnapshot(depth);
        }
    }

    private void HandleStockMessage(string message) => HandleTradeMessage(message);

    private void HandleTradeMessage(string message)
    {
        _watchdog.OnMessageReceived();
        if (_tradeSubscribers.HandlerCount == 0)
        {
            return;
        }

        var receive = new UtcNanoseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L);
        foreach (var evt in FubonNeoTradeMessageParser.ParseTradesMessage(message, specifications: null, () => receive))
        {
            _tradeSubscribers.Publish(evt.Trade);
        }
    }

    private void EnsureHeartbeatTimer()
    {
        _heartbeatTimer ??= new Timer(
            _ => _ = MaybeReconnectForStaleStreamAsync(),
            null,
            TimeSpan.FromSeconds(10),
            TimeSpan.FromSeconds(10));
    }

    private Task MaybeReconnectForStaleStreamAsync()
    {
        if (_connectionOptions is null || !_watchdog.IsStale() || _watchdog.CircuitOpen)
        {
            return Task.CompletedTask;
        }

        _watchdog.ScheduleReconnect(
            "Quote stream heartbeat stale.",
            ReconnectAndResubscribeAsync,
            reason =>
            {
                _onReconnectCircuitTripped?.Invoke(reason);
            });
        return Task.CompletedTask;
    }

    private async Task<bool> ReconnectAndResubscribeAsync(CancellationToken cancellationToken)
    {
        if (_connectionOptions is null)
        {
            return false;
        }

        try
        {
            await DisconnectAsync(cancellationToken).ConfigureAwait(false);
            await ConnectAsync(_connectionOptions, cancellationToken).ConfigureAwait(false);
            List<(FubonDirectoryEntry Instrument, string Session)> subs;
            lock (_gate)
            {
                subs = _tradeSubscriptions.ToList();
                _tradeSubscriptions.Clear();
            }

            _subscriptions = 0;
            foreach (var (instrument, session) in subs)
            {
                await SubscribeTradesAsync(instrument, session, static _ => { }, cancellationToken).ConfigureAwait(false);
            }

            var symbols = subs.Select(s => s.Instrument.InstrumentId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            _onMarketDataReconnect?.Invoke(symbols);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private FubonNeoSession RequireSession() =>
        _session ?? throw new InvalidOperationException("Quote session is not connected.");

    private static bool IsAfterHours(string session) =>
        string.Equals(session, "afterhours", StringComparison.OrdinalIgnoreCase);

    private static bool IsLikelyStockSymbol(string symbol) =>
        symbol.All(char.IsDigit) && symbol.Length is >= 4 and <= 6;

    private static FutOptCallPut? ParseCallPut(string? callPut)
    {
        if (string.Equals(callPut, "CALL", StringComparison.OrdinalIgnoreCase)
            || string.Equals(callPut, "Call", StringComparison.OrdinalIgnoreCase))
        {
            return FutOptCallPut.Call;
        }

        if (string.Equals(callPut, "PUT", StringComparison.OrdinalIgnoreCase)
            || string.Equals(callPut, "Put", StringComparison.OrdinalIgnoreCase))
        {
            return FutOptCallPut.Put;
        }

        return null;
    }

    private static async Task<string> ReadSuccessOrEmptyAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        using (response)
        {
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                throw new InvalidOperationException("Fubon market-data rate limit exceeded (HTTP 429).");
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"Fubon market-data request failed: {(int)response.StatusCode} {json}");
            }

            return string.IsNullOrWhiteSpace(json) ? "{\"data\":[]}" : json;
        }
    }
}
