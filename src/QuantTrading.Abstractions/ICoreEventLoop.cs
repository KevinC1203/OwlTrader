namespace QuantTrading.Abstractions;

public interface ICoreEventLoop
{
    bool IsCoreThread { get; }

    long LastProcessedSequence { get; }

    void Post<T>(T message)
        where T : notnull;

    Task StartAsync(CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);
}