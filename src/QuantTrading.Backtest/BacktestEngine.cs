namespace QuantTrading.Backtest;

using QuantTrading.Abstractions;
using QuantTrading.Cache;
using QuantTrading.Core.Clock;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.Portfolio;
using QuantTrading.Risk;
using QuantTrading.Strategy;

public sealed class BacktestEngine : IBacktestEngine
{
    private readonly Func<BacktestRequest, CancellationToken, Task<IReadOnlyList<Bar>>> _barSource;
    private readonly Func<BacktestRequest, IStrategy> _strategyFactory;
    private int _stopRequested;

    public BacktestEngine(
        Func<BacktestRequest, CancellationToken, Task<IReadOnlyList<Bar>>>? barSource = null,
        Func<BacktestRequest, IStrategy>? strategyFactory = null)
    {
        _barSource = barSource ?? ((_, _) => Task.FromResult<IReadOnlyList<Bar>>(Array.Empty<Bar>()));
        _strategyFactory = strategyFactory ?? (request => new Strategies.NoOpStrategy(request.StrategyId.Value));
    }

    public void RequestStop() => Interlocked.Exchange(ref _stopRequested, 1);

    public async Task<BacktestResult> RunAsync(
        BacktestRequest request,
        IProgress<BacktestProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        Interlocked.Exchange(ref _stopRequested, 0);

        var fillOptions = BacktestFillOptions.FromRequest(request.FillModelConfiguration);
        var eventLog = new BacktestEventLog();
        var fills = new List<Fill>();
        var cache = new TradingCache();
        var marketCache = new MarketDataCache();
        var accountId = new AccountId("backtest");
        var clock = new BacktestClock(request.StartInclusive.Value);
        var currentBarIndex = 0;
        var venue = new SimulatedVenue();
        var risk = new RiskEngine(
            cache,
            new RiskLimits { MaxNetPosition = 10_000, MaxOrderQuantity = 10_000 },
            () => new UtcNanoseconds(clock.UtcNowNs));
        var portfolioEngine = new PortfolioEngine(cache, 1);
        var portfolioView = new PortfolioView(cache);
        var execution = CreateExecution(clock, cache, risk, portfolioEngine, accountId, request.AccountCurrency, eventLog, fills, venue, () => currentBarIndex);
        var dataEngine = new DataEngine(marketCache);
        foreach (var instrument in request.Instruments)
        {
            dataEngine.Subscribe(instrument, MarketDataType.Bar);
        }

        var strategy = _strategyFactory(request);
        var context = new StrategyContext(
            clock,
            new MarketDataView(marketCache),
            portfolioView,
            dataEngine.Subscribe,
            orderRequest =>
            {
                eventLog.Add($"SUBMIT {orderRequest.OrderType} {orderRequest.Quantity.Value}");
                execution.SubmitOrder(new SubmitOrderCommand
                {
                    Request = orderRequest,
                    CorrelationId = Guid.NewGuid(),
                    CommandTimestampNs = clock.UtcNowNs,
                });
            },
            orderId => execution.CancelOrder(new CancelOrderCommand
            {
                OrderId = orderId,
                CorrelationId = Guid.NewGuid(),
                CommandTimestampNs = clock.UtcNowNs,
            }));

        strategy.OnStart(context);
        var bars = await _barSource(request, cancellationToken).ConfigureAwait(false);
        for (var i = 0; i < bars.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Volatile.Read(ref _stopRequested) == 1)
            {
                break;
            }

            currentBarIndex = i;
            var bar = bars[i];
            clock.AdvanceTo(bar.EndTimestamp.Value);

            foreach (var simulated in venue.MatchBar(i, bar, fillOptions))
            {
                var order = execution.GetOrder(simulated.OrderId);
                if (order is null)
                {
                    continue;
                }

                var fill = new Fill
                {
                    FillId = new FillId($"{simulated.OrderId.Value}-b{i}"),
                    OrderId = simulated.OrderId,
                    InstrumentId = order.InstrumentId,
                    Price = new Price(simulated.Price),
                    Quantity = new Quantity(simulated.Quantity),
                    Side = order.Side,
                    Commission = Money.Zero,
                    Currency = request.AccountCurrency,
                    EventTimestamp = bar.StartTimestamp,
                    ReceiveTimestamp = bar.EndTimestamp,
                };
                execution.TryApplyFill(fill, fill.FillId.Value);
            }

            dataEngine.Process(new BarMarketDataEvent
            {
                Envelope = new EventEnvelope
                {
                    EventId = EventId.New(),
                    EventTimestampNs = bar.StartTimestamp.Value,
                    ReceiveTimestampNs = bar.EndTimestamp.Value,
                    Source = "Backtest",
                },
                Kind = MarketDataEventKind.BarClosed,
                Bar = bar,
            });
            strategy.OnBar(bar);
            eventLog.Add($"BAR {bar.StartTimestamp.Value} C={bar.Close.Value}");
            progress?.Report(new BacktestProgress
            {
                CurrentEventTime = bar.EndTimestamp,
                FractionComplete = (i + 1) / (double)bars.Count,
            });
        }

        strategy.OnStop();
        return new BacktestResult
        {
            Request = request,
            Orders = cache.GetAllOrders().ToList(),
            Fills = fills,
            TotalFees = Money.Zero,
            RealizedPnL = new Money(portfolioView.GetRealizedPnL(accountId)),
            ReproducibilityManifest = eventLog.Serialize(),
        };
    }

    private static ExecutionEngine CreateExecution(
        BacktestClock clock,
        TradingCache cache,
        RiskEngine risk,
        PortfolioEngine portfolioEngine,
        AccountId accountId,
        string currency,
        BacktestEventLog eventLog,
        List<Fill> fills,
        SimulatedVenue venue,
        Func<int> currentBarIndex)
    {
        ExecutionEngine? engine = null;
        var client = new SimulatedExecutionClient(order =>
        {
            engine!.ApplyBrokerAccepted(order.OrderId);
            var accepted = engine.GetOrder(order.OrderId);
            if (accepted is not null)
            {
                venue.RegisterAcceptedOrder(accepted, currentBarIndex());
                eventLog.Add($"ACCEPTED {order.OrderId.Value}");
            }
        });
        engine = new ExecutionEngine(
            cache,
            risk,
            () => new UtcNanoseconds(clock.UtcNowNs),
            onFillAccepted: fill =>
            {
                eventLog.Add($"FILL {fill.Quantity.Value}@{fill.Price.Value}");
                portfolioEngine.ApplyFill(accountId, fill);
                fills.Add(fill);
            },
            executionClient: client,
            orderIdFactory: request => new OrderId($"bt-{request.ClientOrderId.Value}"));
        return engine;
    }
}