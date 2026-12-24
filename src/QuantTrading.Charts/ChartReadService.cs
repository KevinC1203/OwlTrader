namespace QuantTrading.Charts;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class ChartReadService
{
    private readonly IDataCatalog _catalog;
    private readonly ChartInstrumentRegistry _instruments;

    public ChartReadService(IDataCatalog catalog, ChartInstrumentRegistry instruments)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _instruments = instruments ?? throw new ArgumentNullException(nameof(instruments));
    }

    public async Task<IReadOnlyList<object>> GetBarsAsync(
        string symbol,
        string exchange,
        string interval,
        long? fromUtcSeconds,
        long? toUtcSeconds,
        int? countBack,
        CancellationToken cancellationToken)
    {
        _ = exchange;
        var barType = ChartBarMapper.IntervalToBarType(interval);
        var nowSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var toNs = ChartBarMapper.UtcSecondsToNanoseconds(toUtcSeconds ?? nowSeconds);
        var fromNs = ChartBarMapper.UtcSecondsToNanoseconds(fromUtcSeconds ?? (nowSeconds - 7 * 86_400));

        var query = new BarQuery
        {
            InstrumentId = new InstrumentId(symbol),
            BarType = barType,
            StartInclusive = fromNs,
            EndExclusive = toNs,
        };

        var bars = new List<ChartBarDto>();
        await foreach (var bar in _catalog.ReadBarsAsync(query, cancellationToken).ConfigureAwait(false))
        {
            bars.Add(ChartBarMapper.ToDto(bar));
        }

        if (countBack is > 0 && bars.Count > countBack)
        {
            bars = bars.Skip(bars.Count - countBack.Value).ToList();
        }

        return bars.Select(SerializeBar).ToList();
    }

    public async Task<object> GetBarsPageAsync(
        string symbol,
        string exchange,
        string interval,
        long beforeUtcSeconds,
        int countBack,
        CancellationToken cancellationToken)
    {
        _ = exchange;
        var barType = ChartBarMapper.IntervalToBarType(interval);
        var endExclusive = ChartBarMapper.UtcSecondsToNanoseconds(beforeUtcSeconds);
        var startInclusive = ChartBarMapper.UtcSecondsToNanoseconds(beforeUtcSeconds - (countBack + 5) * IntervalSeconds(interval));

        var query = new BarQuery
        {
            InstrumentId = new InstrumentId(symbol),
            BarType = barType,
            StartInclusive = startInclusive,
            EndExclusive = endExclusive,
        };

        var bars = new List<ChartBarDto>();
        await foreach (var bar in _catalog.ReadBarsAsync(query, cancellationToken).ConfigureAwait(false))
        {
            bars.Add(ChartBarMapper.ToDto(bar));
        }

        if (bars.Count > countBack)
        {
            bars = bars.Skip(bars.Count - countBack).ToList();
        }

        var hasMore = bars.Count >= countBack;
        long? nextBefore = bars.Count > 0 ? bars[0].TimeUtcSeconds : beforeUtcSeconds;
        return new
        {
            bars = bars.Select(SerializeBar).ToList(),
            hasMore,
            nextBefore,
        };
    }

    public IReadOnlyList<object> SearchSymbols(string query) =>
        _instruments.Search(query)
            .Select(e => (object)new
            {
                symbol = e.Symbol,
                exchange = e.Exchange,
                name = e.Name,
                assetClass = "future",
            })
            .ToList();

    public object GetConfig(string defaultSymbol, string defaultExchange)
    {
        var tick = _instruments.TryGetTickSize(defaultSymbol) ?? 1m;
        return new
        {
            defaultSymbol,
            defaultExchange,
            tickSize = tick,
        };
    }

    private static object SerializeBar(ChartBarDto dto) =>
        new
        {
            time = dto.TimeUtcSeconds,
            open = dto.Open,
            high = dto.High,
            low = dto.Low,
            close = dto.Close,
            volume = dto.Volume,
        };

    private static long IntervalSeconds(string interval) =>
        interval.Trim().ToLowerInvariant() switch
        {
            "1m" => 60,
            _ => 60,
        };
}