namespace QuantTrading.Core.Kernel;

using QuantTrading.Abstractions;
using QuantTrading.Cache;
using QuantTrading.Core.Clock;
using QuantTrading.Core.EventLoop;
using QuantTrading.Core.Execution;
using QuantTrading.Core.Strategy;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.Portfolio;
using QuantTrading.Risk;
using QuantTrading.Strategy;

public sealed class TradingKernel : ITradingKernel, IAsyncDisposable
{
    private readonly TradingCoreEventLoop _loop;
    private readonly ExecutionIoWorker _executionWorker;
    private readonly IClock _clock;
    private readonly StrategyHost _strategyHost = new();
    private readonly PortfolioEngine _portfolioEngine;
    private readonly AccountId _accountId;
    private readonly IExecutionClient _executionClient;
    private readonly Func<OrderRequest, OrderId>? _orderIdFactory;
    private readonly Action<SubmitOrderCommand>? _onSimulatedSubmitLogged;
    private readonly Action<OrderId>? _onSimulatedBrokerAccepted;
    private readonly List<IDisposable> _registrations = [];
    private bool _started;
    private bool _stopped;

    private TradingKernel(
        TradingCoreEventLoop loop,
        ExecutionIoWorker executionWorker,
        IClock clock,
        TradingCache tradingCache,
        MarketDataCache marketCache,
        ExecutionEngine execution,
        DataEngine dataEngine,
        RiskEngine riskEngine,
        PortfolioEngine portfolioEngine,
        AccountId accountId,
        StrategyHost strategyHost,
        IExecutionClient executionClient,
        Func<OrderRequest, OrderId>? orderIdFactory,
        Action<SubmitOrderCommand>? onSimulatedSubmitLogged,
        Action<OrderId>? onSimulatedBrokerAccepted)
    {
        _loop = loop;
        _executionWorker = executionWorker;
        _clock = clock;
        _executionClient = executionClient;
        _orderIdFactory = orderIdFactory;
        _onSimulatedSubmitLogged = onSimulatedSubmitLogged;
        _onSimulatedBrokerAccepted = onSimulatedBrokerAccepted;
        TradingCache = tradingCache;
        MarketCache = marketCache;
        Execution = execution;
        DataEngine = dataEngine;
        RiskEngine = riskEngine;
        _portfolioEngine = portfolioEngine;
        _accountId = accountId;
        _strategyHost = strategyHost;
        MarketData = dataEngine.CreateView();
        Portfolio = new PortfolioView(tradingCache);
    }

    public TradingCache TradingCache { get; }

    public MarketDataCache MarketCache { get; }

    public ExecutionEngine Execution { get; }

    public DataEngine DataEngine { get; }

    public RiskEngine RiskEngine { get; }

    IExecutionEngine ITradingKernel.Execution => Execution;

    IDataEngine ITradingKernel.DataEngine => DataEngine;

    public IClock Clock => _clock;

    public IMarketDataView MarketData { get; }

    public IPortfolioView Portfolio { get; }

    public ICoreEventLoop EventLoop => _loop;

    public static TradingKernel Create(TradingKernelOptions options)
    {
        var loop = new TradingCoreEventLoop(options.EventLoopOptions);
        var tradingCache = new TradingCache();
        var marketCache = new MarketDataCache();
        var clock = options.Clock;
        Action assertCore = CoreThreadAssertions.RequireCoreThread;

        var risk = new RiskEngine(
            tradingCache,
            options.RiskLimits,
            () => new UtcNanoseconds(clock.UtcNowNs));

        var portfolioEngine = new PortfolioEngine(tradingCache, 1);
        var strategyHost = new StrategyHost();
        void PostIngress(IExecutionIngressEvent ingress) => loop.Post(ingress);

        var executionWorker = new ExecutionIoWorker(options.ExecutionClient, PostIngress);
        executionWorker.Start(options.ShutdownToken);

        var execution = new ExecutionEngine(
            tradingCache,
            risk,
            () => new UtcNanoseconds(clock.UtcNowNs),
            publishOrderEvent: strategyHost.OnOrderEvent,
            onFillAccepted: fill =>
            {
                portfolioEngine.ApplyFill(options.AccountId, fill);
                options.OnFillAccepted?.Invoke(fill);
            },
            assertCoreThread: assertCore,
            orderIdFactory: options.OrderIdFactory,
            outboundSink: executionWorker.Sink);

        var dataEngine = new DataEngine(
            marketCache,
            publish: marketEvent => strategyHost.OnMarketData(marketEvent),
            assertCoreThread: assertCore);

        var kernel = new TradingKernel(
            loop,
            executionWorker,
            clock,
            tradingCache,
            marketCache,
            execution,
            dataEngine,
            risk,
            portfolioEngine,
            options.AccountId,
            strategyHost,
            options.ExecutionClient,
            options.OrderIdFactory,
            options.OnSimulatedSubmitLogged,
            options.OnSimulatedBrokerAccepted);

        kernel.RegisterCoreHandlers();
        return kernel;
    }

    public IStrategyContext CreateStrategyContext() =>
        new StrategyContext(
            _clock,
            MarketData,
            Portfolio,
            DataEngine.Subscribe,
            request => Post(new SubmitOrderCommand
            {
                Request = request,
                CorrelationId = Guid.NewGuid(),
                CommandTimestampNs = _clock.UtcNowNs,
            }),
            orderId => Post(new CancelOrderCommand
            {
                OrderId = orderId,
                CorrelationId = Guid.NewGuid(),
                CommandTimestampNs = _clock.UtcNowNs,
            }));

    public void AttachStrategy(IStrategy strategy) =>
        _strategyHost.Attach(strategy, CreateStrategyContext());

    public void DetachStrategy() => _strategyHost.Detach();

    public void Post<T>(T message)
        where T : notnull => _loop.Post(message);

    public IDisposable Subscribe<T>(Action<T> handler)
        where T : notnull => _loop.Subscribe(handler);

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_started)
        {
            return Task.CompletedTask;
        }

        _started = true;
        return _loop.StartAsync(cancellationToken);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
        DetachStrategy();
        await FlushAsync(cancellationToken).ConfigureAwait(false);
        await _executionWorker.CompleteOutboundAsync(cancellationToken).ConfigureAwait(false);
        await _loop.StopAsync(cancellationToken).ConfigureAwait(false);
        await _executionWorker.DisposeAsync().ConfigureAwait(false);
        foreach (var registration in _registrations)
        {
            registration.Dispose();
        }

        _registrations.Clear();
        _started = false;
    }

    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        long last = -1;
        var stableStreak = 0;
        for (var attempt = 0; attempt < 2_000; attempt++)
        {
            await _executionWorker.WhenIdleAsync(cancellationToken).ConfigureAwait(false);
            await Task.Delay(2, cancellationToken).ConfigureAwait(false);
            var pending = _loop.IngressPendingCount;
            var current = _loop.LastProcessedSequence;
            if (pending == 0)
            {
                if (current == last)
                {
                    stableStreak++;
                    if (stableStreak >= 2)
                    {
                        return;
                    }
                }
                else
                {
                    last = current;
                    stableStreak = 0;
                }
            }
            else
            {
                stableStreak = 0;
            }
        }
    }

    public async ValueTask DisposeAsync() =>
        await StopAsync(CancellationToken.None).ConfigureAwait(false);

    private void RegisterCoreHandlers()
    {
        _registrations.Add(_loop.Subscribe<SubmitOrderCommand>(HandleSubmitOrder));
        _registrations.Add(_loop.Subscribe<CancelOrderCommand>(Execution.CancelOrder));
        _registrations.Add(_loop.Subscribe<QuoteMarketDataEvent>(HandleMarketData));
        _registrations.Add(_loop.Subscribe<TradeMarketDataEvent>(HandleMarketData));
        _registrations.Add(_loop.Subscribe<BarMarketDataEvent>(HandleMarketData));
        _registrations.Add(_loop.Subscribe<AdvanceCoreTimeCommand>(HandleAdvanceTime));
        _registrations.Add(_loop.Subscribe<TradingSessionEndedCommand>(_ =>
            Execution.ExpireRodOrdersAtSessionEnd()));
        _registrations.Add(_loop.Subscribe<BrokerOrderAcceptedIngress>(e =>
            Execution.ApplyBrokerAccepted(e.OrderId)));
        _registrations.Add(_loop.Subscribe<BrokerOrderRejectedIngress>(e =>
            Execution.ApplyBrokerRejected(e.OrderId, e.Reason)));
        _registrations.Add(_loop.Subscribe<BrokerCancelSucceededIngress>(e =>
            Execution.ApplyCancelSucceeded(e.OrderId)));
        _registrations.Add(_loop.Subscribe<BrokerCancelFailedIngress>(e =>
            Execution.ApplyCancelFailed(e.OrderId)));
        _registrations.Add(_loop.Subscribe<BrokerFillReceivedIngress>(e =>
            Execution.TryApplyFill(e.Fill, e.DeduplicationKey)));
        _registrations.Add(_loop.Subscribe<BrokerOrderUnknownIngress>(e =>
            Execution.ApplyUnknown(e.OrderId, e.Reason)));
        _registrations.Add(_loop.Subscribe<BrokerRemainderCanceledIngress>(e =>
            Execution.ApplyRemainderCanceled(e.OrderId)));
        _registrations.Add(_loop.Subscribe<BrokerOrderReconciledIngress>(e =>
            Execution.ApplyReconciliationTarget(e.OrderId, e.Target)));
        _registrations.Add(_loop.Subscribe<BrokerConnectionLostIngress>(e =>
        {
            Execution.MarkAllWorkingOrdersUnknown();
            RiskEngine.DisableTrading(e.Reason ?? "Broker connection lost (event 300).");
        }));
        _registrations.Add(_loop.Subscribe<OrderReconciliationEscalatedIngress>(e =>
            RiskEngine.DisableTrading(e.Reason)));
    }

    private void HandleMarketData(MarketDataEvent marketDataEvent)
    {
        DataEngine.Process(marketDataEvent);
        if (marketDataEvent is BarMarketDataEvent barEvent
            && barEvent.Kind == MarketDataEventKind.BarClosed)
        {
            _strategyHost.OnMarketData(barEvent);
        }
    }

    private void HandleAdvanceTime(AdvanceCoreTimeCommand command)
    {
        if (_clock is BacktestClock backtestClock)
        {
            backtestClock.AdvanceTo(command.UtcNanoseconds);
        }
    }

    private void HandleSubmitOrder(SubmitOrderCommand command)
    {
        Execution.SubmitOrder(command);
        if (_executionClient is not ISimulatedExecutionClient)
        {
            return;
        }

        _onSimulatedSubmitLogged?.Invoke(command);
        var orderId = _orderIdFactory?.Invoke(command.Request)
            ?? new OrderId(Guid.NewGuid().ToString("N"));
        Execution.ApplyBrokerAccepted(orderId);
        _onSimulatedBrokerAccepted?.Invoke(orderId);
    }
}

public sealed class TradingKernelOptions
{
    public required IClock Clock { get; init; }

    public required IExecutionClient ExecutionClient { get; init; }

    public required AccountId AccountId { get; init; }

    public required RiskLimits RiskLimits { get; init; }

    public CancellationToken ShutdownToken { get; init; }

    public CoreEventLoopOptions? EventLoopOptions { get; init; }

    public Func<OrderRequest, OrderId>? OrderIdFactory { get; init; }

    public Action<Fill>? OnFillAccepted { get; init; }

    public Action<SubmitOrderCommand>? OnSimulatedSubmitLogged { get; init; }

    public Action<OrderId>? OnSimulatedBrokerAccepted { get; init; }
}