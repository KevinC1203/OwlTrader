using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

public interface ITradingKernel
{
    IClock Clock { get; }

    IMarketDataView MarketData { get; }

    IPortfolioView Portfolio { get; }

    ICoreEventLoop EventLoop { get; }

    IExecutionEngine Execution { get; }

    IDataEngine DataEngine { get; }

    void Post<T>(T message)
        where T : notnull;

    IDisposable Subscribe<T>(Action<T> handler)
        where T : notnull;

    Task StartAsync(CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);

    Task FlushAsync(CancellationToken cancellationToken);
}