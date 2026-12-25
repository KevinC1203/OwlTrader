namespace QuantTrading.Core.Kernel;

using QuantTrading.Abstractions;
using QuantTrading.Cache;
using QuantTrading.Core.Clock;
using QuantTrading.Core.EventLoop;
using QuantTrading.Core.Execution;
using QuantTrading.Core.Reconciliation;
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
    private readonly UnknownOrderReconciliationWorker? _reconciliationWorker;
    private readonly List<IDisposable> _registrations = [];
    private bool _started;
    private bool _stopped;
    private Action<string>? _brokerConnectionLost;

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
        Action<OrderId>? onSimulatedBrokerAccepted,
        UnknownOrderReconciliationWorker? reconciliationWorker)
    {
        _loop = loop;
        _executionWorker = executionWorker;
        _clock = clock;
        _executionClient = executionClient;
        _orderIdFactory = orderIdFactory;
        _onSimulatedSubmitLogged = onSimulatedSubmitLogged;
        _onSimulatedBrokerAccepted = onSimulatedBrokerAccepted;
        _reconciliationWorker = reconciliationWorker;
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

        var riskLimitsProvider = options.AccountRiskLimitsProvider
            ?? new FixedAccountRiskLimitsProvider(options.RiskLimits);
        var risk = new RiskEngine(
            tradingCache,
            riskLimitsProvider,
            () => new UtcNanoseconds(clock.UtcNowNs),
            marketCache,
            options.SessionKind,
            options.MarginRiskSnapshotProvider);

        var portfolioEngine = new PortfolioEngine(tradingCache, 1);
        var strategyHost = new StrategyHost();
        void PostIngress(IExecutionIngressEvent ingress) => loop.Post(ingress);

        UnknownOrderReconciliationWorker? reconciliationWorker = null;
        if (options.BrokerOrderQuery is not null && options.ReconciliationOptions is not null)
        {
            var reconciliationService = new UnknownOrderReconciliationService(
                options.ReconciliationOptions,
                options.BrokerOrderQuery);
            reconciliationWorker = new UnknownOrderReconciliationWorker(reconciliationService, PostIngress);
        }

        var routingBook = options.RoutingBook ?? new OrderExecutionRoutingBook();

        var executionWorker = new ExecutionIoWorker(
            options.ExecutionClient,
            PostIngress,
            eventJournal: options.EventJournal,
            utcNowNs: () => clock.UtcNowNs);
        executionWorker.Start(options.ShutdownToken);

        var execution = new ExecutionEngine(
            tradingCache,
            risk,
            () => new UtcNanoseconds(clock.UtcNowNs),
            publishOrderEvent: strategyHost.OnOrderEvent,
            onFillAccepted: fill =>
            {
                var order = tradingCache.GetOrder(fill.OrderId);
                var accountId = order?.AccountId ?? options.AccountId;
                portfolioEngine.ApplyFill(accountId, fill);
                tradingCache.RecordFill(accountId, fill);
                options.OnFillAccepted?.Invoke(fill);
            },
            assertCoreThread: assertCore,
            orderIdFactory: options.OrderIdFactory,
            outboundSink: executionWorker.Sink,
            instrumentSpecifications: options.InstrumentSpecifications,
            outrightResolver: options.OutrightInstrumentResolver,
            tradingDay: options.TradingDay,
            sessionKind: options.SessionKind,
            requireVerifiedProducts: options.RequireVerifiedProducts,
            accountCatalog: options.AccountCatalog,
            routingBook: routingBook,
            requireAccountIdOnOrders: options.RequireAccountIdOnOrders);

        var dataEngine = new DataEngine(
            marketCache,
            publish: null,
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
            options.OnSimulatedBrokerAccepted,
            reconciliationWorker);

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

    public void SetBrokerConnectionLostHandler(Action<string> handler) =>
        _brokerConnectionLost = handler ?? throw new ArgumentNullException(nameof(handler));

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
        if (_reconciliationWorker is not null)
        {
            await _reconciliationWorker.DisposeAsync().ConfigureAwait(false);
        }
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
        _registrations.Add(_loop.Subscribe<ModifyOrderCommand>(Execution.ModifyOrder));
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
        _registrations.Add(_loop.Subscribe<BrokerModifySucceededIngress>(e =>
            Execution.ApplyModifySucceeded(e.OrderId, e.AppliedModification)));
        _registrations.Add(_loop.Subscribe<BrokerModifyFailedIngress>(e =>
            Execution.ApplyModifyFailed(e.OrderId, e.Reason)));
        _registrations.Add(_loop.Subscribe<BrokerFillReceivedIngress>(e =>
            Execution.TryApplyFill(e.Fill, e.DeduplicationKey)));
        _registrations.Add(_loop.Subscribe<BrokerOrderUnknownIngress>(HandleBrokerUnknown));
        _registrations.Add(_loop.Subscribe<BrokerRemainderCanceledIngress>(e =>
            Execution.ApplyRemainderCanceled(e.OrderId)));
        _registrations.Add(_loop.Subscribe<BrokerOrderReconciledIngress>(e =>
            Execution.ApplyReconciliationTarget(e.OrderId, e.Target)));
        _registrations.Add(_loop.Subscribe<BrokerConnectionLostIngress>(e =>
        {
            Execution.MarkAllWorkingOrdersUnknown();
            var reason = e.Reason ?? "Broker connection lost (event 300).";
            if (_brokerConnectionLost is not null)
            {
                _brokerConnectionLost(reason);
                return;
            }

            RiskEngine.DisableTrading(reason);
        }));
        _registrations.Add(_loop.Subscribe<OrderReconciliationEscalatedIngress>(e =>
            RiskEngine.DisableTrading(e.Reason)));
        _registrations.Add(_loop.Subscribe<BrokerOrderReconciliationResultIngress>(e =>
        {
            if (e.Escalated)
            {
                RiskEngine.DisableTrading(e.Reason ?? "Reconciliation escalated.");
                return;
            }

            Execution.ApplyReconciliationPlan(
                e.OrderId,
                new OrderReconciliationPlanner.Plan(e.Target, e.FillQuantityDelta, false, null));
        }));
        _registrations.Add(_loop.Subscribe<PositionReconciliationFailedIngress>(e =>
            RiskEngine.DisableTrading(e.Reason)));
        _registrations.Add(_loop.Subscribe<CoreIngressLatencyObserved>(e =>
        {
            if (e.Level == CoreIngressHealthLevel.Critical)
            {
                RiskEngine.DisableTrading(
                    $"Core ingress latency {e.IngressAge.TotalMilliseconds:F0}ms exceeds critical SLA.");
            }
        }));
    }

    public void ImportBrokerPositionsIfFlat(IReadOnlyList<BrokerPositionLine> brokerLines)
    {
        BrokerPositionImporter.TryImportIfLocalFlat(
            TradingCache,
            _portfolioEngine,
            _accountId,
            brokerLines,
            () => new UtcNanoseconds(_clock.UtcNowNs));
    }

    public void ApplyBrokerPositionMarks(IReadOnlyList<BrokerPositionLine> brokerLines)
    {
        ArgumentNullException.ThrowIfNull(brokerLines);
        foreach (var line in brokerLines)
        {
            if (line.SignedLots == 0 || line.IsSpread)
            {
                continue;
            }

            if (line.MarketPrice is decimal mark and > 0)
            {
                _portfolioEngine.MarkUnrealized(_accountId, line.InstrumentId, new Price(mark));
            }

            if (line.UnrealizedProfit is decimal pnl
                && TradingCache.GetPosition(_accountId, line.InstrumentId) is { } position)
            {
                TradingCache.UpsertPosition(position with { UnrealizedPnL = new Money(pnl) });
            }
        }
    }

    public async Task<PositionReconciliationService.Result> ReconcilePositionsAsync(
        IBrokerPositionQuery positionQuery,
        CancellationToken cancellationToken)
    {
        await FlushAsync(cancellationToken).ConfigureAwait(false);
        var service = new StartupPositionReconciliation(
            TradingCache,
            Execution,
            _portfolioEngine,
            positionQuery,
            _accountId,
            () => new UtcNanoseconds(_clock.UtcNowNs));
        var result = await service.RunAsync(cancellationToken).ConfigureAwait(false);
        if (!result.IsAligned && result.HaltTrading)
        {
            PostIngress(new PositionReconciliationFailedIngress(result.Reason ?? "Position reconciliation failed."));
            await FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    private void PostIngress(IExecutionIngressEvent ingress) => _loop.Post(ingress);

    private void HandleBrokerUnknown(BrokerOrderUnknownIngress ingress)
    {
        Execution.ApplyUnknown(ingress.OrderId, ingress.Reason);
        if (_reconciliationWorker is null)
        {
            return;
        }

        var order = Execution.GetOrder(ingress.OrderId);
        if (order is null || order.Status != OrderStatus.Unknown)
        {
            return;
        }

        _reconciliationWorker.Enqueue(new UnknownReconciliationJob(
            order.OrderId,
            order.ClientOrderId,
            order.OriginalQuantity.Value,
            order.FilledQuantity.Value,
            order.LeavesQuantity.Value,
            order.ClosedQuantity.Value));
    }

    private void HandleMarketData(MarketDataEvent marketDataEvent)
    {
        DataEngine.Process(marketDataEvent);
        if (marketDataEvent is TradeMarketDataEvent tradeEvent
            && tradeEvent.Kind == MarketDataEventKind.TradeReceived
            && !tradeEvent.Trade.IsTrial
            && MarketCache.IsSubscribed(tradeEvent.Trade.InstrumentId, MarketDataType.Trade))
        {
            _strategyHost.OnMarketData(tradeEvent);
            return;
        }

        if (marketDataEvent is QuoteMarketDataEvent quoteEvent
            && quoteEvent.Kind == MarketDataEventKind.QuoteReceived
            && MarketCache.IsSubscribed(quoteEvent.Quote.InstrumentId, MarketDataType.Quote))
        {
            _strategyHost.OnMarketData(quoteEvent);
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

    public IAccountRiskLimitsProvider? AccountRiskLimitsProvider { get; init; }

    public CancellationToken ShutdownToken { get; init; }

    public CoreEventLoopOptions? EventLoopOptions { get; init; }

    public Func<OrderRequest, OrderId>? OrderIdFactory { get; init; }

    public Action<Fill>? OnFillAccepted { get; init; }

    public Action<SubmitOrderCommand>? OnSimulatedSubmitLogged { get; init; }

    public Action<OrderId>? OnSimulatedBrokerAccepted { get; init; }

    public ITradingEventJournal? EventJournal { get; init; }

    public IInstrumentSpecificationSource? InstrumentSpecifications { get; init; }

    public IOutrightInstrumentResolver? OutrightInstrumentResolver { get; init; }

    public Func<DateOnly>? TradingDay { get; init; }

    public Func<TradingSessionKind>? SessionKind { get; init; }

    public bool RequireVerifiedProducts { get; init; }

    public IBrokerOrderQuery? BrokerOrderQuery { get; init; }

    public ExecutionReconciliationOptions? ReconciliationOptions { get; init; }

    public IAccountBindingCatalog? AccountCatalog { get; init; }

    public IOrderExecutionRoutingBook? RoutingBook { get; init; }

    public bool RequireAccountIdOnOrders { get; init; }

    public IMarginRiskSnapshotProvider? MarginRiskSnapshotProvider { get; init; }
}