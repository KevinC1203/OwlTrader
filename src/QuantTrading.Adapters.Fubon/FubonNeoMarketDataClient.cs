namespace QuantTrading.Adapters.Fubon;

using FugleMarketData.WebsocketClient;
using FugleMarketData.WebsocketModels;
using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class FubonNeoMarketDataClient : IDataClient
{
    private readonly FubonNeoSession _session;
    private readonly Action<MarketDataEvent> _postIngress;
    private readonly IInstrumentSpecificationSource? _specifications;
    private readonly Func<UtcNanoseconds> _clock;
    private readonly HashSet<(InstrumentId Id, MarketDataType Type, bool AfterHours)> _subscriptions = new();
    private readonly object _gate = new();
    private FugleWebsocketFutOptClient? _ws;

    public FubonNeoMarketDataClient(
        FubonNeoSession session,
        Action<MarketDataEvent> postIngress,
        Func<UtcNanoseconds>? clock = null,
        IInstrumentSpecificationSource? specifications = null)
    {
        _session = session;
        _postIngress = postIngress;
        _specifications = specifications;
        _clock = clock ?? (() => new UtcNanoseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L));
    }

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        _session.Connect();
        _session.EnsureRealtime();
        var ws = _session.Sdk.MarketData?.WebSocketClient?.FutureOption
            ?? throw new InvalidOperationException("Fubon market data WebSocket is unavailable after login.");
        ws.OnMessage = HandleMessage;
        await ws.Connect().ConfigureAwait(false);
        _ws = ws;
        await ResubscribeAllAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        if (_ws is not null)
        {
            await _ws.Disconnect().ConfigureAwait(false);
            _ws = null;
        }
    }

    public async Task SubscribeAsync(
        InstrumentId instrumentId,
        MarketDataType dataType,
        CancellationToken cancellationToken)
    {
        var brokerSymbol = FubonInstrumentSymbols.ResolveMarketDataSymbol(_specifications, instrumentId)
            ?? instrumentId.Value;
        var afterHours = false;
        lock (_gate)
        {
            _subscriptions.Add((instrumentId, dataType, afterHours));
        }

        if (_ws is null || dataType is not (MarketDataType.Trade or MarketDataType.Quote))
        {
            return;
        }

        var channel = dataType == MarketDataType.Trade
            ? FutureOptionChannel.Trades
            : FutureOptionChannel.Books;
        await _ws.Subscribe(
            channel,
            new FutureOptionParams { Symbol = brokerSymbol, AfterHours = afterHours }).ConfigureAwait(false);
    }

    public Task UnsubscribeAsync(
        InstrumentId instrumentId,
        MarketDataType dataType,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        lock (_gate)
        {
            _subscriptions.RemoveWhere(s => s.Id == instrumentId && s.Type == dataType);
        }

        return Task.CompletedTask;
    }

    private void HandleMessage(string message)
    {
        foreach (var evt in FubonNeoTradeMessageParser.ParseTradesMessage(message, _specifications, _clock))
        {
            _postIngress(evt);
        }

        foreach (var evt in FubonNeoBooksMessageParser.ParseBooksMessage(message, _specifications, _clock))
        {
            _postIngress(evt);
        }
    }

    private async Task ResubscribeAllAsync(CancellationToken cancellationToken)
    {
        if (_ws is null)
        {
            return;
        }

        List<(InstrumentId Id, MarketDataType Type, bool AfterHours)> copy;
        lock (_gate)
        {
            copy = _subscriptions.ToList();
        }

        foreach (var (id, type, afterHours) in copy)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await SubscribeAsync(id, type, cancellationToken).ConfigureAwait(false);
        }
    }
}