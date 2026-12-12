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
        var engine = new BacktestEngine(LoadBarsAsync, CreateStrategy);
        return engine.RunAsync(request, progress, cancellationToken);
    }

    private static IStrategy CreateStrategy(BacktestRequest request)
    {
        if (request.StrategyId.Value.Equals("limit-next-bar", StringComparison.OrdinalIgnoreCase))
        {
            var limit = decimal.Parse(request.StrategyParameters.GetValueOrDefault("limit", "20000"));
            return new LimitOnFirstBarStrategy(request.Instruments[0], limit);
        }

        return new NoOpStrategy(request.StrategyId.Value);
    }

    private async Task<IReadOnlyList<Bar>> LoadBarsAsync(BacktestRequest request, CancellationToken cancellationToken)
    {
        var bars = new List<Bar>();
        if (request.Instruments.Count == 0 || request.BarTypes.Count == 0)
        {
            return bars;
        }

        var query = new BarQuery
        {
            InstrumentId = request.Instruments[0],
            BarType = request.BarTypes[0],
            StartInclusive = request.StartInclusive,
            EndExclusive = request.EndExclusive,
        };
        await foreach (var bar in _catalog.ReadBarsAsync(query, cancellationToken).ConfigureAwait(false))
        {
            bars.Add(bar);
        }

        return bars;
    }
}