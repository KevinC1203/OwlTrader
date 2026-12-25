namespace QuantTrading.Charts;

using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using QuantTrading.Backtest.BarHistorical;
using QuantTrading.DataEngine;
using QuantTrading.TradingCalendar;

public sealed class ChartLiveBarHub : IAsyncDisposable
{
    private readonly Func<QuantTrading.Abstractions.ITradingKernel?> _kernelAccessor;
    private readonly Func<QuantTrading.Domain.InstrumentId, QuantTrading.Domain.BarType, QuantTrading.Domain.Bar?>? _quoteBars;
    private readonly TaifexHolidayCalendar? _holidays;
    private readonly ConcurrentDictionary<string, ChannelWriter<byte[]>> _subscribers = new();
    private readonly ConcurrentDictionary<string, string> _lastSerialized = new();
    private readonly ConcurrentDictionary<string, ChartLiveBarCoalescer.LiveIntervalBucket?> _liveBuckets = new();
    private readonly CancellationTokenSource _cts = new();
    private Task? _pumpTask;

    public ChartLiveBarHub(
        Func<QuantTrading.Abstractions.ITradingKernel?> kernelAccessor,
        Func<QuantTrading.Domain.InstrumentId, QuantTrading.Domain.BarType, QuantTrading.Domain.Bar?>? quoteBars = null,
        TaifexHolidayCalendar? holidays = null)
    {
        _kernelAccessor = kernelAccessor;
        _quoteBars = quoteBars;
        _holidays = holidays;
    }

    public void Start() =>
        _pumpTask ??= Task.Run(() => PumpAsync(_cts.Token));

    public IDisposable Subscribe(string symbol, string exchange, string interval, Action<byte[]> onEvent)
    {
        var key = SubscriptionKey(symbol, exchange, interval);
        var channel = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions
        {
            SingleReader = false,
            SingleWriter = true,
        });
        _subscribers[key] = channel.Writer;
        var registration = new HubSubscription(() =>
        {
            _subscribers.TryRemove(key, out _);
            _lastSerialized.TryRemove(key, out _);
            _liveBuckets.TryRemove(key, out _);
            channel.Writer.TryComplete();
        });

        _ = Task.Run(async () =>
        {
            await foreach (var payload in channel.Reader.ReadAllAsync(_cts.Token).ConfigureAwait(false))
            {
                onEvent(payload);
            }
        }, _cts.Token);

        return registration;
    }

    private async Task PumpAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var kernel = _kernelAccessor();
                if (kernel is not null || _quoteBars is not null)
                {
                    foreach (var key in _subscribers.Keys.ToArray())
                    {
                        var parts = key.Split('|', StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length < 3)
                        {
                            continue;
                        }

                        var symbol = parts[0];
                        var interval = parts[2];
                        if (!ChartBarMapper.TryParseInterval(interval, out _))
                        {
                            continue;
                        }

                        var instrumentId = new QuantTrading.Domain.InstrumentId(symbol);
                        var minuteBar = kernel?.MarketData.GetLastBar(instrumentId, BarAggregation.OneMinute)
                            ?? _quoteBars?.Invoke(instrumentId, BarAggregation.OneMinute);
                        var dailyBar = kernel?.MarketData.GetLastBar(instrumentId, BarAggregation.OneDay)
                            ?? _quoteBars?.Invoke(instrumentId, BarAggregation.OneDay);
                        var session = "both";
                        _liveBuckets.TryGetValue(key, out var bucketState);
                        var bar = ChartLiveBarCoalescer.SelectLiveBar(
                            minuteBar,
                            dailyBar,
                            interval,
                            session,
                            _holidays,
                            ref bucketState);
                        _liveBuckets[key] = bucketState;
                        if (bar is null)
                        {
                            continue;
                        }

                        var dto = ChartBarMapper.ToDto(bar);
                        var json = JsonSerializer.Serialize(new { bar = SerializeBar(dto) });
                        if (_lastSerialized.TryGetValue(key, out var prior) && prior == json)
                        {
                            continue;
                        }

                        _lastSerialized[key] = json;
                        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { bar = SerializeBar(dto) });
                        if (_subscribers.TryGetValue(key, out var writer))
                        {
                            writer.TryWrite(bytes);
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // keep pump alive for chart UX
            }

            await Task.Delay(300, cancellationToken).ConfigureAwait(false);
        }
    }

    private static string SubscriptionKey(string symbol, string exchange, string interval) =>
        $"{symbol.ToUpperInvariant()}|{exchange.ToUpperInvariant()}|{interval.Trim().ToLowerInvariant()}";

    private static object SerializeBar(ChartBarDto dto) =>
        new
        {
            time = dto.TimeUtcSeconds,
            open = dto.Open,
            high = dto.High,
            low = dto.Low,
            close = dto.Close,
            volume = dto.Volume,
        };

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        if (_pumpTask is not null)
        {
            try
            {
                await _pumpTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        foreach (var pair in _subscribers)
        {
            pair.Value.TryComplete();
        }

        _subscribers.Clear();
        _lastSerialized.Clear();
        _liveBuckets.Clear();
        _cts.Dispose();
    }

    private sealed class HubSubscription(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }
}