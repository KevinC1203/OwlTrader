namespace QuantTrading.Charts;

using QuantTrading.Adapters.Fubon;

/// <summary>Last market depth per logical instrument id for chart DOM ladder.</summary>
public sealed class ChartMarketDepthCache
{
    private readonly object _gate = new();
    private readonly Dictionary<string, ChartMarketDepthDto> _byInstrument = new(StringComparer.OrdinalIgnoreCase);

    public void Update(FubonNeoDepthSnapshot snapshot, IReadOnlyDictionary<string, string>? logicalAliases = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var dto = ToDto(snapshot);
        lock (_gate)
        {
            _byInstrument[snapshot.InstrumentId] = dto;
            if (logicalAliases is not null)
            {
                foreach (var (physical, logical) in logicalAliases)
                {
                    if (string.Equals(physical, snapshot.InstrumentId, StringComparison.OrdinalIgnoreCase))
                    {
                        _byInstrument[logical] = dto;
                    }
                }
            }
        }
    }

    public void UpdateTopOfBook(
        string instrumentId,
        decimal bid,
        decimal bidSize,
        decimal ask,
        decimal askSize,
        decimal ltp)
    {
        var dto = new ChartMarketDepthDto(
            ltp,
            [new ChartMarketDepthLevelDto(bid, bidSize)],
            [new ChartMarketDepthLevelDto(ask, askSize)],
            DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        lock (_gate)
        {
            _byInstrument[instrumentId] = dto;
        }
    }

    public ChartMarketDepthDto? TryGet(string symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return null;
        }

        lock (_gate)
        {
            return _byInstrument.TryGetValue(symbol, out var dto) ? dto : null;
        }
    }

    private static ChartMarketDepthDto ToDto(FubonNeoDepthSnapshot snapshot) =>
        new(
            snapshot.Ltp,
            snapshot.Bids.Select(l => new ChartMarketDepthLevelDto(l.Price, l.Size)).ToList(),
            snapshot.Asks.Select(l => new ChartMarketDepthLevelDto(l.Price, l.Size)).ToList(),
            snapshot.TimeUtcSec);
}

public sealed record ChartMarketDepthLevelDto(decimal Price, decimal Qty);

public sealed record ChartMarketDepthDto(
    decimal Ltp,
    IReadOnlyList<ChartMarketDepthLevelDto> Bids,
    IReadOnlyList<ChartMarketDepthLevelDto> Asks,
    long TimeSec);