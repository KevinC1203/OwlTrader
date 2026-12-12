namespace QuantTrading.Adapters.Fubon;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

/// <summary>Skeleton market-data adapter delegating to an injected source.</summary>
public sealed class FubonFixtureMarketDataAdapter : IDataClient
{
    private readonly Func<CancellationToken, IAsyncEnumerable<MarketDataEvent>> _source;

    private readonly Action<MarketDataEvent> _postIngress;

    public FubonFixtureMarketDataAdapter(
        Func<CancellationToken, IAsyncEnumerable<MarketDataEvent>> source,
        Action<MarketDataEvent> postIngress)
    {
        _source = source;
        _postIngress = postIngress;
    }

    public Task ConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task DisconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task SubscribeAsync(
        InstrumentId instrumentId,
        MarketDataType dataType,
        CancellationToken cancellationToken) => Task.CompletedTask;

    public Task UnsubscribeAsync(
        InstrumentId instrumentId,
        MarketDataType dataType,
        CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task PumpAsync(CancellationToken cancellationToken)
    {
        await foreach (var marketEvent in _source(cancellationToken).WithCancellation(cancellationToken))
        {
            _postIngress(marketEvent);
        }
    }
}