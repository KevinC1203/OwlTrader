namespace QuantTrading.Live.MarketData;

using QuantTrading.Abstractions;

public interface IMarketDataDriver
{
    Task RunAsync(ITradingKernel kernel, CancellationToken cancellationToken);
}