namespace QuantTrading.Charts;

using QuantTrading.Abstractions;
using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Core.Strategy;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy;
using QuantTrading.Strategy.Live;

public enum ChartLiveStrategyState
{
    Stopped,
    WarmingUp,
    Running,
    Error,
}

public sealed record ChartLiveStrategyStatus(
    ChartLiveStrategyState State,
    string? Error,
    int VirtualNetQuantity,
    decimal VirtualAvgEntryPrice,
    int StrategyNetQuantity,
    decimal StrategyEntryPrice);

public sealed class ChartLiveStrategyRunner : IDisposable
{
    private static readonly TimeZoneInfo Taipei = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "Taipei Standard Time" : "Asia/Taipei");

    private readonly string _entryId;
    private readonly StrategyBase _strategy;
    private readonly ChartStrategyEntry _entry;
    private readonly StrategyLiveOrderRouter _orderRouter;
    private readonly IStrategyContext _context;
    private readonly LiveBarSeriesStore[] _seriesStores;
    private readonly TaipeiSessionBarAggregator[] _aggregators;
    private readonly StrategyHost _host = new();
    private readonly object _gate = new();
    private ChartLiveStrategyState _state = ChartLiveStrategyState.Stopped;
    private string? _error;
    private bool _liveOrdersEnabled;

    public ChartLiveStrategyRunner(
        string entryId,
        StrategyBase strategy,
        ChartStrategyEntry entry,
        StrategyLiveOrderRouter orderRouter,
        IStrategyContext context)
    {
        _entryId = entryId;
        _strategy = strategy;
        _entry = entry;
        _orderRouter = orderRouter;
        _context = context;
        var refs = entry.ReferenceSeries ?? [];
        var count = 1 + refs.Count;
        _seriesStores = new LiveBarSeriesStore[count];
        _aggregators = new TaipeiSessionBarAggregator[count];
        for (var i = 0; i < count; i++)
        {
            _seriesStores[i] = new LiveBarSeriesStore();
            var cfg = i == 0
                ? (entry.InstrumentId, entry.BarType, entry.Session)
                : (refs[i - 1].InstrumentId, refs[i - 1].BarType, refs[i - 1].Session);
            if (!BarAggregation.TryParseInterval(cfg.Item2, out var barType, out var minutes))
            {
                throw new NotSupportedException($"Interval '{cfg.Item2}' is not supported.");
            }

            _aggregators[i] = new TaipeiSessionBarAggregator(barType, minutes, cfg.Item3, "ChartLiveStrategyRunner");
        }

        _host.Attach(strategy, context);
    }

    public ChartLiveStrategyStatus GetStatus()
    {
        lock (_gate)
        {
            var vp = _orderRouter.VirtualPositions.Get(_entryId);
            return new ChartLiveStrategyStatus(
                _state,
                _error,
                vp.NetQuantity,
                vp.AvgEntryPrice,
                _strategy.CurrentContracts,
                _strategy.EntryPrice);
        }
    }

    public void WarmupWithHistoricalBars(IReadOnlyList<IReadOnlyList<Bar>> loaded)
    {
        SetState(ChartLiveStrategyState.WarmingUp, null);
        for (var i = 0; i < loaded.Count; i++)
        {
            _seriesStores[i].SeedHistory(loaded[i]);
        }

        _strategy.ConfigureBarSeries(_seriesStores.Select(s => s.SnapshotForStrategy()).ToArray());
        var lastIndex = _seriesStores[0].ClosedCount - 1;
        if (lastIndex >= 0)
        {
            _strategy.RunBarClose(lastIndex);
            _strategy.DrainOrderIntents();
        }

        _liveOrdersEnabled = true;
        SetState(ChartLiveStrategyState.Running, null);
    }

    public async Task WarmupAsync(BarHistoricalLoader loader, CancellationToken cancellationToken)
    {
        SetState(ChartLiveStrategyState.WarmingUp, null);
        var end = new UtcNanoseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L);
        var start = new UtcNanoseconds(end.Value - (long)TimeSpan.FromDays(120).TotalMilliseconds * 1_000_000L);
        var maxBars = _strategy.MaxBarsBack + 5;
        var refs = _entry.ReferenceSeries ?? [];
        var loaded = new List<IReadOnlyList<Bar>> { await loader.LoadAsync(
            new BarDataSeriesConfig(_entry.InstrumentId, _entry.BarType, _entry.Session),
            start,
            end,
            maxBars,
            cancellationToken).ConfigureAwait(false) };
        foreach (var r in refs)
        {
            loaded.Add(await loader.LoadAsync(
                new BarDataSeriesConfig(r.InstrumentId, r.BarType, r.Session),
                start,
                end,
                maxBars,
                cancellationToken).ConfigureAwait(false));
        }

        WarmupWithHistoricalBars(loaded);
    }

    public void OnTrade(TradeTick trade)
    {
        lock (_gate)
        {
            if (_state is ChartLiveStrategyState.Error or ChartLiveStrategyState.Stopped)
            {
                return;
            }

            try
            {
                ProcessTradeLocked(trade);
            }
            catch (Exception ex)
            {
                _state = ChartLiveStrategyState.Error;
                _error = ex.Message;
            }
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _liveOrdersEnabled = false;
            _state = ChartLiveStrategyState.Stopped;
            _host.Detach();
        }
    }

    public void Dispose() => Stop();

    private void ProcessTradeLocked(TradeTick trade)
    {
        var refs = _entry.ReferenceSeries ?? [];
        for (var seriesIndex = 0; seriesIndex < _aggregators.Length; seriesIndex++)
        {
            var symbol = seriesIndex == 0 ? _entry.InstrumentId : refs[seriesIndex - 1].InstrumentId;
            if (!string.Equals(trade.InstrumentId.Value, symbol, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var bar in _aggregators[seriesIndex].OnTrade(trade))
            {
                HandleBar(seriesIndex, bar);
            }
        }
    }

    private void HandleBar(int seriesIndex, Bar bar)
    {
        if (!_seriesStores[seriesIndex].TryApplyTickBar(bar, out var index, out var barClosed))
        {
            return;
        }

        if (seriesIndex != 0)
        {
            return;
        }

        RefreshStrategySeries();
        if (index < 0)
        {
            return;
        }

        if (barClosed)
        {
            _strategy.RunBarClose(index);
            _host.OnMarketData(BarEvent(bar, MarketDataEventKind.BarClosed));
            FireAndForgetOrders(bar.Close.Value);
        }
        else if (_strategy.EvaluateOnTick)
        {
            _strategy.RunBarIntraBar(index);
            _host.OnMarketData(BarEvent(bar, MarketDataEventKind.BarUpdated));
            FireAndForgetOrders(bar.Close.Value);
        }
    }

    private static BarMarketDataEvent BarEvent(Bar bar, MarketDataEventKind kind) =>
        new()
        {
            Envelope = new EventEnvelope
            {
                EventId = EventId.New(),
                EventTimestampNs = bar.EndTimestamp.Value,
                ReceiveTimestampNs = bar.EndTimestamp.Value,
                Source = "ChartLiveStrategyRunner",
            },
            Kind = kind,
            Bar = bar,
        };

    private void RefreshStrategySeries() =>
        _strategy.ConfigureBarSeries(_seriesStores.Select(s => s.SnapshotForStrategy()).ToArray());

    private void FireAndForgetOrders(decimal referencePrice)
    {
        if (!_liveOrdersEnabled)
        {
            _strategy.DrainOrderIntents();
            return;
        }

        var intents = _strategy.DrainOrderIntents();
        if (intents.Count == 0)
        {
            return;
        }

        var tradingDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Taipei));
        _ = _orderRouter.RouteIntentsAsync(_entryId, _strategy, intents, referencePrice, tradingDay, CancellationToken.None);
    }

    private void SetState(ChartLiveStrategyState state, string? error)
    {
        lock (_gate)
        {
            _state = state;
            _error = error;
        }
    }
}