namespace QuantTrading.Adapters.Fubon;

using System.Collections.Concurrent;
using System.Text.Json;
using FugleMarketData.WebsocketClient;
using FugleMarketData.WebsocketModels;
using QuantTrading.Domain;

/// <summary>
/// Abstraction over a single Fubon futures/options market-data WebSocket connection
/// so <see cref="FubonNeoWebSocketPool"/> can manage multiple sharded connections and
/// be verified deterministically in tests.
/// </summary>
public interface IFubonFutOptWebSocketClient
{
    bool IsConnected { get; }

    Action<string>? OnMessage { get; set; }

    Action<string>? OnDisconnected { get; set; }

    Action<string>? OnError { get; set; }

    Task ConnectAsync(CancellationToken cancellationToken);

    Task DisconnectAsync(CancellationToken cancellationToken);

    Task SubscribeAsync(
        string brokerSymbol,
        MarketDataType dataType,
        bool afterHours,
        CancellationToken cancellationToken);

    Task UnsubscribeAsync(
        string brokerSymbol,
        MarketDataType dataType,
        bool afterHours,
        CancellationToken cancellationToken);
}

/// <summary>
/// Production wrapper around <see cref="FugleWebsocketFutOptClient"/> that enables SDK
/// ping/pong liveness checks, guards callback exceptions so the SDK receive loop stays alive,
/// and tracks server-assigned channel IDs for clean unsubscribes.
/// </summary>
public sealed class FubonSdkFutOptWebSocketClient : IFubonFutOptWebSocketClient
{
    private const int DefaultConnectTimeoutMs = 5000;
    private readonly FugleWebsocketFutOptClient _inner;
    private readonly ConcurrentDictionary<(string Channel, string Symbol, bool AfterHours), string> _channelIds = new();

    public FubonSdkFutOptWebSocketClient(FugleWebsocketFutOptClient inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
        _inner.OnMessage = HandleInnerMessage;
        _inner.OnDisconnected = reason => HandleInnerDisconnected(reason ?? "disconnected");
        _inner.OnClose = reason => HandleInnerDisconnected(reason ?? "closed");
        _inner.OnError = error => HandleInnerError(error ?? "error");
        _inner.OnException = ex => HandleInnerError(ex?.Message ?? "exception");
    }

    public bool IsConnected => _inner.IsConnected;

    public Action<string>? OnMessage { get; set; }

    public Action<string>? OnDisconnected { get; set; }

    public Action<string>? OnError { get; set; }

    public static IFubonFutOptWebSocketClient CreateFromSession(FubonNeoSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var client = session.CreateFutOptWebSocketClient();
        return new FubonSdkFutOptWebSocketClient(client);
    }

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _inner.Connect(DefaultConnectTimeoutMs, enablePingPong: true)
            .AsTask()
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        _channelIds.Clear();
        await _inner.Disconnect().ConfigureAwait(false);
    }

    public async Task SubscribeAsync(
        string brokerSymbol,
        MarketDataType dataType,
        bool afterHours,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brokerSymbol);
        cancellationToken.ThrowIfCancellationRequested();
        var channel = MapChannel(dataType);
        await _inner.Subscribe(
            channel,
            new FutureOptionParams { Symbol = brokerSymbol.Trim(), AfterHours = afterHours })
            .AsTask()
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task UnsubscribeAsync(
        string brokerSymbol,
        MarketDataType dataType,
        bool afterHours,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brokerSymbol);
        cancellationToken.ThrowIfCancellationRequested();
        var channelName = MapChannelName(dataType);
        if (_channelIds.TryRemove((channelName, brokerSymbol.Trim(), afterHours), out var channelId)
            && !string.IsNullOrWhiteSpace(channelId))
        {
            await _inner.Unsubscribe(channelId)
                .AsTask()
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private void HandleInnerMessage(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        if (message.Contains("\"subscribed\"", StringComparison.Ordinal))
        {
            TryRecordSubscribedChannelId(message);
        }

        try
        {
            OnMessage?.Invoke(message);
        }
        catch (Exception ex)
        {
            // Never let callback exceptions bubble out and close the Fubon SDK receive thread.
            HandleInnerError(ex.Message);
        }
    }

    private void HandleInnerDisconnected(string reason)
    {
        // Server-side subscriptions do not survive a WebSocket disconnect.
        _channelIds.Clear();
        try
        {
            OnDisconnected?.Invoke(reason);
        }
        catch (Exception ex)
        {
            HandleInnerError(ex.Message);
        }
    }

    private void HandleInnerError(string error)
    {
        try
        {
            OnError?.Invoke(error);
        }
        catch
        {
            // Never let callback exceptions propagate into the Fubon SDK thread.
        }
    }

    private void TryRecordSubscribedChannelId(string message)
    {
        try
        {
            using var doc = JsonDocument.Parse(message);
            var root = doc.RootElement;
            if (!root.TryGetProperty("event", out var eventEl)
                || !string.Equals(eventEl.GetString(), "subscribed", StringComparison.Ordinal))
            {
                return;
            }

            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            var id = data.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
            var channel = data.TryGetProperty("channel", out var chEl) ? chEl.GetString() : null;
            var symbol = data.TryGetProperty("symbol", out var symEl) ? symEl.GetString() : null;
            var afterHours = data.TryGetProperty("afterHours", out var ahEl) && ahEl.ValueKind == JsonValueKind.True;
            if (!string.IsNullOrWhiteSpace(id)
                && !string.IsNullOrWhiteSpace(channel)
                && !string.IsNullOrWhiteSpace(symbol))
            {
                _channelIds[(channel.Trim().ToLowerInvariant(), symbol.Trim(), afterHours)] = id.Trim();
            }
        }
        catch (JsonException)
        {
            // Ignore malformed control frames when extracting channel IDs.
        }
    }

    private static FutureOptionChannel MapChannel(MarketDataType dataType) => dataType switch
    {
        MarketDataType.Trade => FutureOptionChannel.Trades,
        MarketDataType.Quote => FutureOptionChannel.Books,
        _ => throw new NotSupportedException($"Fubon futopt WebSocket does not support market data type '{dataType}'."),
    };

    private static string MapChannelName(MarketDataType dataType) => dataType switch
    {
        MarketDataType.Trade => "trades",
        MarketDataType.Quote => "books",
        _ => throw new NotSupportedException($"Fubon futopt WebSocket does not support market data type '{dataType}'."),
    };
}
