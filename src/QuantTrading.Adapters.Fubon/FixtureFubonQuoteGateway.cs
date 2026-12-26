namespace QuantTrading.Adapters.Fubon;

using QuantTrading.Domain;

public sealed class FixtureFubonQuoteGateway : IFubonQuoteGateway
{
    private readonly List<FubonDirectoryEntry> _directory;
    private readonly List<FubonProductSpecEntry> _products;
    private readonly Dictionary<string, FubonSymbolTickerSnapshot> _tickers;
    private readonly Dictionary<string, List<FubonHistoryBar>> _bars;
    private readonly Dictionary<string, List<FubonHistoryTick>> _ticks;
    private readonly FubonTradeSubscriberHub _tradeSubscribers = new();
    private readonly HashSet<(string InstrumentId, string Session, Action<TradeTick> Handler)> _tradeHandlerKeys = new();
    private bool _connected;

    public FixtureFubonQuoteGateway(
        IEnumerable<FubonDirectoryEntry>? directory = null,
        IEnumerable<FubonProductSpecEntry>? products = null,
        Dictionary<string, FubonSymbolTickerSnapshot>? tickers = null,
        Dictionary<string, List<FubonHistoryBar>>? bars = null,
        Dictionary<string, List<FubonHistoryTick>>? ticks = null)
    {
        _directory = directory?.ToList() ?? [];
        _products = products?.ToList() ?? [];
        _tickers = tickers ?? new Dictionary<string, FubonSymbolTickerSnapshot>(StringComparer.OrdinalIgnoreCase);
        _bars = bars ?? new Dictionary<string, List<FubonHistoryBar>>(StringComparer.Ordinal);
        _ticks = ticks ?? new Dictionary<string, List<FubonHistoryTick>>(StringComparer.Ordinal);
    }

    public bool IsConnected => _connected;

    public int HistoryApiCalls { get; private set; }

    public int ConnectCount { get; private set; }

    public Task ConnectAsync(FubonNeoConnectionOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        options.ValidateOrThrow();
        _connected = true;
        ConnectCount++;
        return Task.CompletedTask;
    }

    public Task DisconnectAsync(CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        _connected = false;
        _tradeSubscribers.Clear();
        _tradeHandlerKeys.Clear();
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<FubonDirectoryEntry>> ListDirectoryAsync(
        FubonQuoteAssetClass assetClass,
        CancellationToken cancellationToken)
    {
        EnsureConnected();
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<FubonDirectoryEntry> rows = _directory.Where(e => e.AssetClass == assetClass).ToList();
        return Task.FromResult(rows);
    }

    public Task<IReadOnlyList<FubonProductSpecEntry>> ListFutOptProductsAsync(
        FubonQuoteAssetClass assetClass,
        CancellationToken cancellationToken)
    {
        EnsureConnected();
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<FubonProductSpecEntry> rows = _products.Where(p => p.AssetClass == assetClass).ToList();
        return Task.FromResult(rows);
    }

    public Task<FubonSymbolTickerSnapshot?> TryGetTickerSnapshotAsync(
        string brokerSymbol,
        CancellationToken cancellationToken)
    {
        EnsureConnected();
        cancellationToken.ThrowIfCancellationRequested();
        _tickers.TryGetValue(brokerSymbol.Trim(), out var ticker);
        return Task.FromResult(ticker);
    }

    public Task<FubonHistoryResult<FubonHistoryBar>> GetHistoricalBarsAsync(
        FubonHistoryQuery query,
        CancellationToken cancellationToken)
    {
        EnsureConnected();
        cancellationToken.ThrowIfCancellationRequested();
        HistoryApiCalls++;
        var key = BarKey(query.Instrument.InstrumentId, query.Kind, query.Session);
        if (!_bars.TryGetValue(key, out var rows) || rows.Count == 0)
        {
            return Task.FromResult(new FubonHistoryResult<FubonHistoryBar>
            {
                Rows = [],
                NotFound = true,
                ApiCalls = 1,
            });
        }

        var filtered = rows
            .Where(b =>
            {
                var day = DateOnly.FromDateTime(b.StartTaipei.DateTime);
                return day >= query.FromTaipei && day <= query.ToTaipei;
            })
            .ToList();
        return Task.FromResult(new FubonHistoryResult<FubonHistoryBar>
        {
            Rows = filtered,
            NotFound = filtered.Count == 0,
            ApiCalls = 1,
        });
    }

    public Task<FubonHistoryResult<FubonHistoryBar>> GetIntradayBarsAsync(
        FubonDirectoryEntry instrument,
        string session,
        CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));
        return GetHistoricalBarsAsync(
            new FubonHistoryQuery
            {
                Instrument = instrument,
                Kind = "1m",
                FromTaipei = today,
                ToTaipei = today,
                Session = session,
            },
            cancellationToken);
    }

    public Task<FubonHistoryResult<FubonHistoryTick>> GetLatestSessionTicksAsync(
        FubonDirectoryEntry instrument,
        string session,
        CancellationToken cancellationToken)
    {
        EnsureConnected();
        cancellationToken.ThrowIfCancellationRequested();
        HistoryApiCalls++;
        var key = TickKey(instrument.InstrumentId, session);
        _ticks.TryGetValue(key, out var rows);
        return Task.FromResult(new FubonHistoryResult<FubonHistoryTick>
        {
            Rows = rows ?? [],
            NotFound = rows is null || rows.Count == 0,
            ApiCalls = 1,
        });
    }

    public Task SubscribeTradesAsync(
        FubonDirectoryEntry instrument,
        string session,
        Action<TradeTick> onTrade,
        CancellationToken cancellationToken)
    {
        EnsureConnected();
        cancellationToken.ThrowIfCancellationRequested();
        var key = (instrument.InstrumentId, session, onTrade);
        if (!_tradeHandlerKeys.Add(key))
        {
            return Task.CompletedTask;
        }

        _tradeSubscribers.Subscribe(onTrade);
        return Task.CompletedTask;
    }

    public void PublishTrade(TradeTick trade, string session = "regular")
    {
        _ = session;
        _tradeSubscribers.Publish(trade);
    }

    public ValueTask DisposeAsync()
    {
        _connected = false;
        return ValueTask.CompletedTask;
    }

    public static string BarKey(string instrumentId, string kind, string session) =>
        $"{instrumentId}|{kind}|{session}";

    public static string TickKey(string instrumentId, string session) =>
        $"{instrumentId}|tick|{session}";

    private void EnsureConnected()
    {
        if (!_connected)
        {
            throw new InvalidOperationException("Quote session is not connected.");
        }
    }
}
