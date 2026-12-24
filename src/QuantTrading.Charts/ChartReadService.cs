namespace QuantTrading.Charts;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class ChartReadService
{
    private readonly IDataCatalog _catalog;
    private readonly ChartInstrumentRegistry _instruments;
    private readonly Func<string, string, long, long, string?, CancellationToken, Task>? _ensureHistory;
    private readonly Func<string, IReadOnlyList<ChartSymbolEntry>>? _extraSearch;

    public ChartReadService(
        IDataCatalog catalog,
        ChartInstrumentRegistry instruments,
        Func<string, string, long, long, string?, CancellationToken, Task>? ensureHistory = null,
        Func<string, IReadOnlyList<ChartSymbolEntry>>? extraSearch = null)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _instruments = instruments ?? throw new ArgumentNullException(nameof(instruments));
        _ensureHistory = ensureHistory;
        _extraSearch = extraSearch;
    }

    public async Task<IReadOnlyList<object>> GetBarsAsync(
        string symbol,
        string exchange,
        string interval,
        long? fromUtcSeconds,
        long? toUtcSeconds,
        int? countBack,
        CancellationToken cancellationToken,
        string? session = null)
    {
        _ = exchange;
        var barType = ChartBarMapper.IntervalToBarType(interval);
        var nowSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var toNs = ChartBarMapper.UtcSecondsToNanoseconds(toUtcSeconds ?? nowSeconds);
        var fromSeconds = fromUtcSeconds ?? (nowSeconds - 7 * 86_400);
        if (_ensureHistory is not null)
        {
            try
            {
                await _ensureHistory(symbol, interval, fromSeconds, toUtcSeconds ?? nowSeconds, session, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException)
            {
                // Chart still reads whatever parquet already has.
            }
        }

        var fromNs = ChartBarMapper.UtcSecondsToNanoseconds(fromSeconds);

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
        CancellationToken cancellationToken,
        string? session = null)
    {
        _ = exchange;
        var barType = ChartBarMapper.IntervalToBarType(interval);
        var startSeconds = beforeUtcSeconds - (countBack + 5) * IntervalSeconds(interval);
        if (_ensureHistory is not null)
        {
            try
            {
                await _ensureHistory(symbol, interval, startSeconds, beforeUtcSeconds, session, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException)
            {
            }
        }

        var endExclusive = ChartBarMapper.UtcSecondsToNanoseconds(beforeUtcSeconds);
        var startInclusive = ChartBarMapper.UtcSecondsToNanoseconds(startSeconds);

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

    public IReadOnlyList<object> SearchSymbols(string query)
    {
        var matches = _instruments.Search(query).ToList();
        if (_extraSearch is not null)
        {
            foreach (var extra in _extraSearch(query))
            {
                if (matches.Any(e => string.Equals(e.Symbol, extra.Symbol, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                matches.Add(extra);
            }
        }

        return matches
            .Select(e => (object)new
            {
                symbol = e.Symbol,
                exchange = e.Exchange,
                name = e.Name,
                assetClass = e.AssetClass,
            })
            .ToList();
    }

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
            "1d" => 86_400,
            _ => 60,
        };
}