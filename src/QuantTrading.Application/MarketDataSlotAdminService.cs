namespace QuantTrading.Application;

using System.Globalization;
using System.Text;
using QuantTrading.DataCatalog;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.Domain;

public sealed class MarketDataSlotAdminService
{
    private readonly ParquetDataCatalog _catalog;

    public MarketDataSlotAdminService(ParquetDataCatalog catalog)
    {
        _catalog = catalog;
    }

    public IReadOnlyList<CatalogDatasetEntry> ListSlotDatasets(string sourceId, string symbolCode) =>
        _catalog.Store.ListDatasetsForSlot(CatalogDataSourceIds.Normalize(sourceId), symbolCode.Trim().ToUpperInvariant());

    public MarketDataSlotSummary SummarizeSlot(string sourceId, string symbolCode)
    {
        var rows = ListSlotDatasets(sourceId, symbolCode);
        if (rows.Count == 0)
        {
            return new MarketDataSlotSummary(sourceId, symbolCode, "—", []);
        }

        var parts = rows
            .Select(r =>
            {
                var range = FormatNsRange(r.MinTimeNs, r.MaxTimeNs);
                var kind = string.Equals(r.Kind, "tick", StringComparison.OrdinalIgnoreCase)
                    ? "tick"
                    : r.BarType ?? "?";
                return $"{kind}:{r.RowCount}@{range}";
            })
            .ToList();
        var label = string.Join("; ", parts);
        return new MarketDataSlotSummary(sourceId, symbolCode, label, rows);
    }

    public DataSourcesStatus GetDataSourcesStatus()
    {
        var discovered = CatalogSymbolDiscovery.Discover(_catalog.Store.RootDirectory);
        var counts = discovered
            .GroupBy(d => CatalogDataSourceIds.Normalize(d.StorageSourceId))
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        return new DataSourcesStatus
        {
            CustomCount = counts.GetValueOrDefault(CatalogDataSourceIds.Custom),
            FubonCount = counts.GetValueOrDefault(CatalogDataSourceIds.Fubon),
            TaifexCount = counts.GetValueOrDefault(CatalogDataSourceIds.Taifex),
            CatalogRoot = _catalog.Store.RootDirectory,
        };
    }

    public async Task<string> ExportBarsCsvAsync(
        string sourceId,
        string symbolCode,
        string resolution,
        CancellationToken cancellationToken)
    {
        var source = CatalogDataSourceIds.Normalize(sourceId);
        var code = symbolCode.Trim().ToUpperInvariant();
        var barType = new BarType(resolution.Trim().ToLowerInvariant());
        var query = new BarQuery
        {
            InstrumentId = new InstrumentId(code),
            BarType = barType,
            StartInclusive = new UtcNanoseconds(0),
            EndExclusive = new UtcNanoseconds(long.MaxValue / 2),
            StorageSourceId = source,
        };
        var sb = new StringBuilder();
        sb.AppendLine("start_ns,end_ns,open,high,low,close,volume,source");
        await foreach (var bar in _catalog.ReadBarsAsync(query, cancellationToken).ConfigureAwait(false))
        {
            sb.Append(bar.StartTimestamp.Value).Append(',');
            sb.Append(bar.EndTimestamp.Value).Append(',');
            sb.Append(bar.Open.Value.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(bar.High.Value.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(bar.Low.Value.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(bar.Close.Value.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(bar.Volume.Value.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.AppendLine(bar.Source);
        }

        return sb.ToString();
    }

    public Task DeleteSlotDataAsync(
        string sourceId,
        string symbolCode,
        string kind,
        string? resolution,
        CancellationToken cancellationToken) =>
        _catalog.Store.DeleteSlotDataAsync(
            CatalogDataSourceIds.Normalize(sourceId),
            symbolCode.Trim().ToUpperInvariant(),
            kind.Trim().ToLowerInvariant(),
            string.IsNullOrWhiteSpace(resolution) ? null : resolution.Trim().ToLowerInvariant(),
            cancellationToken);

    private static string FormatNsRange(long? minNs, long? maxNs)
    {
        if (minNs is null || maxNs is null)
        {
            return "?";
        }

        static string F(long ns)
        {
            var ms = ns / 1_000_000L;
            return DateTimeOffset.FromUnixTimeMilliseconds(ms).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return $"{F(minNs.Value)}–{F(maxNs.Value)}";
    }
}

public sealed record MarketDataSlotSummary(
    string SourceId,
    string SymbolCode,
    string DataRangeLabel,
    IReadOnlyList<CatalogDatasetEntry> Datasets);

public sealed class DataSourcesStatus
{
    public int CustomCount { get; init; }

    public int FubonCount { get; init; }

    public int TaifexCount { get; init; }

    public string? CatalogRoot { get; init; }
}