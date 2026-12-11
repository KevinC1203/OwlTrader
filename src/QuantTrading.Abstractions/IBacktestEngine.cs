using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

public interface IBacktestEngine
{
    Task<BacktestResult> RunAsync(
        BacktestRequest request,
        IProgress<BacktestProgress>? progress,
        CancellationToken cancellationToken);

    void RequestStop();
}