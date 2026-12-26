namespace QuantTrading.Backtest.BarHistorical;

using QuantTrading.Abstractions;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public static class ContinuousContractDailyMetricsLoader
{
    private static readonly TimeZoneInfo Taipei = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");

    public static ContinuousDailyMetricsLoader Create(IDataCatalog catalog) =>
        (instrumentId, storageSourceId) => Load(catalog, instrumentId, storageSourceId);

    public static IReadOnlyList<DatedCustomFuturesDailyMetrics> Load(
        IDataCatalog catalog,
        string instrumentId,
        string? storageSourceId)
    {
        foreach (var candidate in CandidateInstrumentIds(instrumentId))
        {
            var rows = ReadDaily(catalog, candidate, storageSourceId);
            if (rows.Count > 0)
            {
                return rows;
            }
        }

        return [];
    }

    private static List<DatedCustomFuturesDailyMetrics> ReadDaily(
        IDataCatalog catalog,
        string instrumentId,
        string? storageSourceId)
    {
        var query = new BarQuery
        {
            InstrumentId = new InstrumentId(instrumentId),
            BarType = new BarType("1d"),
            StartInclusive = new UtcNanoseconds(0),
            EndExclusive = new UtcNanoseconds(long.MaxValue / 2),
            StorageSourceId = string.IsNullOrWhiteSpace(storageSourceId)
                ? null
                : CatalogDataSourceIds.Normalize(storageSourceId),
        };
        return ReadDailyAsync(catalog, query).GetAwaiter().GetResult();
    }

    private static async Task<List<DatedCustomFuturesDailyMetrics>> ReadDailyAsync(IDataCatalog catalog, BarQuery query)
    {
        var list = new List<DatedCustomFuturesDailyMetrics>();
        await foreach (var bar in catalog.ReadBarsAsync(query, CancellationToken.None).ConfigureAwait(false))
        {
            var local = TimeZoneInfo.ConvertTime(
                DateTimeOffset.FromUnixTimeMilliseconds(bar.EndTimestamp.Value / 1_000_000L),
                Taipei);
            var day = DateOnly.FromDateTime(local.DateTime);
            list.Add(new DatedCustomFuturesDailyMetrics(day, new CustomFuturesDailyMetrics(bar.Volume.Value, 0m)));
        }

        list.Sort((a, b) => a.TradingDay.CompareTo(b.TradingDay));
        return list;
    }

    private static IEnumerable<string> CandidateInstrumentIds(string instrumentId)
    {
        yield return instrumentId;
        var dash = instrumentId.IndexOf('-');
        if (dash > 0 && dash < instrumentId.Length - 1)
        {
            yield return string.Concat(instrumentId.AsSpan(0, dash), instrumentId.AsSpan(dash + 1));
        }
        else if (instrumentId.Length > 6
                 && char.IsLetter(instrumentId[0])
                 && int.TryParse(instrumentId.AsSpan(instrumentId.Length - 6), out _))
        {
            yield return string.Concat(
                instrumentId.AsSpan(0, instrumentId.Length - 6),
                "-",
                instrumentId.AsSpan(instrumentId.Length - 6));
        }
    }
}