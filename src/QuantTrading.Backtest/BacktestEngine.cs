namespace QuantTrading.Backtest;

using QuantTrading.Abstractions;
using QuantTrading.Core.Clock;
using QuantTrading.Core.Kernel;
using QuantTrading.Domain;
using QuantTrading.Risk;

public sealed class BacktestEngine : IBacktestEngine
{
    private readonly Func<BacktestRequest, CancellationToken, Task<IReadOnlyList<TradeTick>>> _tradeSource;
    private readonly Func<BacktestRequest, IStrategy> _strategyFactory;
    private int _stopRequested;

    public BacktestEngine(
        Func<BacktestRequest, CancellationToken, Task<IReadOnlyList<TradeTick>>>? tradeSource = null,
        Func<BacktestRequest, IStrategy>? strategyFactory = null)
    {
        _tradeSource = tradeSource ?? ((_, _) => Task.FromResult<IReadOnlyList<TradeTick>>(Array.Empty<TradeTick>()));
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

        var eventLog = new BacktestEventLog();
        var fills = new List<Fill>();
        var accountId = new AccountId("backtest");
        var clock = new BacktestClock(request.StartInclusive.Value);
        var venue = new SimulatedVenue();
        var currentTradeIndex = 0;
        var submissionTradeIndexByTick = new Queue<int>();
        var acceptedSubmissionTradeIndex = 0;
        TradingKernel? kernelRef = null;
        var kernel = TradingKernel.Create(new TradingKernelOptions
        {
            Clock = clock,
            AccountId = accountId,
            RiskLimits = new RiskLimits { MaxNetPosition = 10_000, MaxOrderQuantity = 10_000 },
            ShutdownToken = cancellationToken,
            ExecutionClient = new SimulatedExecutionClient(),
            OrderIdFactory = req => new OrderId($"bt-{req.ClientOrderId.Value}"),
            OnFillAccepted = fill =>
            {
                eventLog.Add($"FILL {fill.Quantity.Value}@{fill.Price.Value}");
                fills.Add(fill);
            },
            OnSimulatedSubmitLogged = command =>
            {
                eventLog.Add($"SUBMIT {command.Request.OrderType} {command.Request.Quantity.Value}");
                if (submissionTradeIndexByTick.Count > 0)
                {
                    acceptedSubmissionTradeIndex = submissionTradeIndexByTick.Dequeue();
                }
            },
            OnSimulatedBrokerAccepted = orderId =>
            {
                eventLog.Add($"ACCEPTED {orderId.Value}");
                var accepted = kernelRef!.Execution.GetOrder(orderId);
                if (accepted is not null)
                {
                    venue.RegisterAcceptedOrder(accepted, acceptedSubmissionTradeIndex);
                }
            },
        });
        kernelRef = kernel;

        kernel.Subscribe<BacktestMatchTradeIngress>(ingress =>
        {
            var fillOptions = BacktestFillOptions.FromRequest(ingress.FillModelConfiguration);
            foreach (var simulated in venue.MatchTrade(ingress.TradeIndex, ingress.Trade, fillOptions))
            {
                var order = kernel.Execution.GetOrder(simulated.OrderId);
                if (order is null)
                {
                    continue;
                }

                var fill = new Fill
                {
                    FillId = new FillId($"{simulated.OrderId.Value}-t{ingress.TradeIndex}"),
                    OrderId = simulated.OrderId,
                    InstrumentId = order.InstrumentId,
                    Price = new Price(simulated.Price),
                    Quantity = new Quantity(simulated.Quantity),
                    Side = order.Side,
                    Commission = Money.Zero,
                    Currency = request.AccountCurrency,
                    EventTimestamp = ingress.Trade.EventTimestamp,
                    ReceiveTimestamp = ingress.Trade.ReceiveTimestamp,
                };
                _ = kernel.Execution.TryApplyFill(fill, fill.FillId.Value);
            }
        });

        var strategy = _strategyFactory(request);
        kernel.AttachStrategy(strategy);
        await kernel.StartAsync(cancellationToken).ConfigureAwait(false);
        foreach (var instrument in request.Instruments)
        {
            kernel.DataEngine.Subscribe(instrument, MarketDataType.Trade);
            kernel.DataEngine.Subscribe(instrument, MarketDataType.Bar);
        }

        await kernel.FlushAsync(cancellationToken).ConfigureAwait(false);
        var ticks = await _tradeSource(request, cancellationToken).ConfigureAwait(false);
        for (var i = 0; i < ticks.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Volatile.Read(ref _stopRequested) == 1)
            {
                break;
            }

            currentTradeIndex = i;
            var trade = ticks[i];
            var eventTs = trade.EventTimestamp.Value;
            submissionTradeIndexByTick.Enqueue(i);
            kernel.Post(new AdvanceCoreTimeCommand { UtcNanoseconds = eventTs });
            kernel.Post(new TradeMarketDataEvent
            {
                Envelope = new EventEnvelope
                {
                    EventId = EventId.New(),
                    EventTimestampNs = eventTs,
                    ReceiveTimestampNs = trade.ReceiveTimestamp.Value,
                    Source = "Backtest",
                },
                Kind = MarketDataEventKind.TradeReceived,
                Trade = trade,
            });
            await kernel.FlushAsync(cancellationToken).ConfigureAwait(false);
            kernel.Post(new BacktestMatchTradeIngress
            {
                TradeIndex = i,
                Trade = trade,
                FillModelConfiguration = request.FillModelConfiguration,
            });
            await kernel.FlushAsync(cancellationToken).ConfigureAwait(false);
            progress?.Report(new BacktestProgress
            {
                CurrentEventTime = trade.EventTimestamp,
                FractionComplete = (i + 1) / (double)ticks.Count,
            });
            eventLog.Add($"TRADE {trade.EventTimestamp.Value} P={trade.Price.Value}");
        }

        await kernel.FlushAsync(cancellationToken).ConfigureAwait(false);
        kernel.DetachStrategy();
        await kernel.StopAsync(cancellationToken).ConfigureAwait(false);

        var portfolioView = kernel.Portfolio;
        return new BacktestResult
        {
            Request = request,
            Orders = kernel.TradingCache.GetAllOrders().ToList(),
            Fills = fills,
            TotalFees = Money.Zero,
            RealizedPnL = new Money(portfolioView.GetRealizedPnL(accountId)),
            ReproducibilityManifest = eventLog.Serialize(),
        };
    }
}