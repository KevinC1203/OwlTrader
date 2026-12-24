namespace QuantTrading.Backtest.BarHistorical;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed record BarDataSeriesConfig(
    string InstrumentId,
    string Interval,
    string Session);

public sealed class BarHistoricalLoader
{
    private readonly IDataCatalog _catalog;

    public BarHistoricalLoader(IDataCatalog catalog) => _catalog = catalog;

    public async Task<IReadOnlyList<Bar>> LoadAsync(
        BarDataSeriesConfig config,
        UtcNanoseconds startInclusive,
        UtcNanoseconds endExclusive,
        int? maxBars,
        CancellationToken cancellationToken)
    {
        if (!ChartBarInterval.TryParse(config.Interval, out _, out var minutes))
        {
            throw new NotSupportedException($"Interval '{config.Interval}' is not supported.");
        }

        var storageType = ChartBarInterval.ToStorageBarType(config.Interval);
        var query = new BarQuery
        {
            InstrumentId = new InstrumentId(config.InstrumentId),
            BarType = storageType,
            StartInclusive = startInclusive,
            EndExclusive = endExclusive,
        };

        var raw = new List<Bar>();
        await foreach (var bar in _catalog.ReadBarsAsync(query, cancellationToken).ConfigureAwait(false))
        {
            raw.Add(bar);
        }

        raw.Sort((a, b) => a.EndTimestamp.Value.CompareTo(b.EndTimestamp.Value));

        if (ChartBarInterval.RequiresResample(config.Interval))
        {
            raw = BarResampler.Resample(raw, minutes).ToList();
        }

        raw = TaipeiSessionBarFilter.Filter(raw, config.Session).ToList();

        if (maxBars is > 0 && raw.Count > maxBars.Value)
        {
            raw = raw.Skip(raw.Count - maxBars.Value).ToList();
        }

        return raw;
    }
}