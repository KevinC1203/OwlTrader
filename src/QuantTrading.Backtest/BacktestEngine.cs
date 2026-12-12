namespace QuantTrading.Backtest;

using QuantTrading.Abstractions;
using QuantTrading.Core.Clock;
using QuantTrading.Core.Kernel;
using QuantTrading.Domain;
using QuantTrading.Risk;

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

        var eventLog = new BacktestEventLog();
        var fills = new List<Fill>();
        var accountId = new AccountId("backtest");
        var clock = new BacktestClock(request.StartInclusive.Value);
        var venue = new SimulatedVenue();
        var currentBarIndex = 0;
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
                eventLog.Add($"SUBMIT {command.Request.OrderType} {command.Request.Quantity.Value}"),
            OnSimulatedBrokerAccepted = orderId =>
            {
                eventLog.Add($"ACCEPTED {orderId.Value}");
                var accepted = kernelRef!.Execution.GetOrder(orderId);
                if (accepted is not null)
                {
                    venue.RegisterAcceptedOrder(accepted, currentBarIndex);
                }
            },
        });
        kernelRef = kernel;

        kernel.Subscribe<BarMarketDataEvent>(barEvent =>
        {
            if (barEvent.Kind == MarketDataEventKind.BarClosed)
            {
                eventLog.Add($"BAR {barEvent.Bar.StartTimestamp.Value} C={barEvent.Bar.Close.Value}");
            }
        });

        kernel.Subscribe<BacktestMatchBarIngress>(ingress =>
        {
            var fillOptions = BacktestFillOptions.FromRequest(ingress.FillModelConfiguration);
            foreach (var simulated in venue.MatchBar(ingress.BarIndex, ingress.Bar, fillOptions))
            {
                var order = kernel.Execution.GetOrder(simulated.OrderId);
                if (order is null)
                {
                    continue;
                }

                var fill = new Fill
                {
                    FillId = new FillId($"{simulated.OrderId.Value}-b{ingress.BarIndex}"),
                    OrderId = simulated.OrderId,
                    InstrumentId = order.InstrumentId,
                    Price = new Price(simulated.Price),
                    Quantity = new Quantity(simulated.Quantity),
                    Side = order.Side,
                    Commission = Money.Zero,
                    Currency = request.AccountCurrency,
                    EventTimestamp = ingress.Bar.StartTimestamp,
                    ReceiveTimestamp = ingress.Bar.EndTimestamp,
                };
                _ = kernel.Execution.TryApplyFill(fill, fill.FillId.Value);
            }
        });

        var strategy = _strategyFactory(request);
        kernel.AttachStrategy(strategy);
        await kernel.StartAsync(cancellationToken).ConfigureAwait(false);
        foreach (var instrument in request.Instruments)
        {
            kernel.DataEngine.Subscribe(instrument, MarketDataType.Bar);
        }

        await kernel.FlushAsync(cancellationToken).ConfigureAwait(false);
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
            kernel.Post(new AdvanceCoreTimeCommand { UtcNanoseconds = bar.EndTimestamp.Value });
            kernel.Post(new BacktestMatchBarIngress
            {
                BarIndex = i,
                Bar = bar,
                FillModelConfiguration = request.FillModelConfiguration,
            });
            kernel.Post(new BarMarketDataEvent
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
            progress?.Report(new BacktestProgress
            {
                CurrentEventTime = bar.EndTimestamp,
                FractionComplete = (i + 1) / (double)bars.Count,
            });
            await kernel.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        await kernel.FlushAsync(cancellationToken).ConfigureAwait(false);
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