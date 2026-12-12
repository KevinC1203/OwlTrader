namespace QuantTrading.Application;

using QuantTrading.Abstractions;
using QuantTrading.Backtest;
using QuantTrading.Backtest.Strategies;
using QuantTrading.DataCatalog;
using QuantTrading.Domain;

public sealed class BacktestApplicationService : IBacktestApplicationService
{
    private readonly IDataCatalog _catalog;

    public BacktestApplicationService(DataCatalogOptions catalogOptions)
        : this(new ParquetDataCatalog(catalogOptions))
    {
    }

    public BacktestApplicationService(IDataCatalog catalog) => _catalog = catalog;

    public Task<BacktestResult> RunAsync(
        BacktestRequest request,
        IProgress<BacktestProgress>? progress,
        CancellationToken cancellationToken)
    {
        var engine = new BacktestEngine(LoadTradesAsync, CreateStrategy);
        return engine.RunAsync(request, progress, cancellationToken);
    }

    private static IStrategy CreateStrategy(BacktestRequest request)
    {
        if (request.StrategyId.Value.Equals("limit-next-bar", StringComparison.OrdinalIgnoreCase)
            || request.StrategyId.Value.Equals("limit-on-first-trade", StringComparison.OrdinalIgnoreCase))
        {
            var limit = decimal.Parse(request.StrategyParameters.GetValueOrDefault("limit", "20000"));
            return new LimitOnFirstTradeStrategy(request.Instruments[0], limit);
        }

        return new NoOpStrategy(request.StrategyId.Value);
    }

    private async Task<IReadOnlyList<TradeTick>> LoadTradesAsync(
        BacktestRequest request,
        CancellationToken cancellationToken)
    {
        var ticks = new List<TradeTick>();
        if (request.Instruments.Count == 0)
        {
            return ticks;
        }

        var query = new TradeQuery
        {
            InstrumentId = request.Instruments[0],
            StartInclusive = request.StartInclusive,
            EndExclusive = request.EndExclusive,
        };
        await foreach (var tick in _catalog.ReadTradesAsync(query, cancellationToken).ConfigureAwait(false))
        {
            ticks.Add(tick);
        }

        return ticks;
    }
}