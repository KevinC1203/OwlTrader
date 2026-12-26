namespace QuantTrading.DataCatalog;

using System.Runtime.CompilerServices;
using QuantTrading.Abstractions;
using QuantTrading.DataCatalog.Import;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.DataValidation;
using QuantTrading.Domain;

public sealed class ParquetDataCatalog : IDataCatalog
{
    private readonly DataCatalogOptions _options;
    private readonly ParquetCatalogStore _store;
    private readonly DelimitedMarketDataParser _parser = new();

    public ParquetDataCatalog(DataCatalogOptions options)
    {
        _options = options;
        _store = new ParquetCatalogStore(options.RootDirectory);
    }

    public Task<IReadOnlyList<Instrument>> GetInstrumentsAsync(
        InstrumentQuery query,
        CancellationToken cancellationToken) =>
        InstrumentsCatalogLoader.LoadAsync(_options.InstrumentsConfigPath, query, cancellationToken);

    public async Task ImportBarsAsync(BarImportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var lines = await File.ReadAllLinesAsync(request.SourceFilePath, cancellationToken).ConfigureAwait(false);
        var bars = ParseLegacyBarLines(request, lines);
        foreach (var bar in bars)
        {
            BarInvariants.Validate(bar);
        }

        var report = BarSeriesValidator.Validate(bars);
        if (report.Issues.Count > 0)
        {
            throw new InvalidDataException($"Bar series validation failed: {report.Issues[0].Code}");
        }

        await _store.WriteBarsAsync(
            bars,
            request.InstrumentId,
            request.BarType,
            request.SourceFilePath,
            profileId: null,
            request.SourceFilePath,
            cancellationToken,
            storageSourceId: null).ConfigureAwait(false);
    }

    public async Task<CatalogImportResult> ImportFromProfileAsync(
        CatalogImportRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateImportRequest(request);
        var profile = ResolveProfile(request);
        var instrumentId = request.InstrumentId
            ?? throw new InvalidOperationException("InstrumentId is required for profile import.");
        var storageCode = string.IsNullOrWhiteSpace(request.StorageSymbolCode)
            ? instrumentId.Value
            : request.StorageSymbolCode.Trim();
        var storageSourceId = string.IsNullOrWhiteSpace(request.StorageSourceId)
            ? null
            : CatalogDataSourceIds.Normalize(request.StorageSourceId);
        if (!string.IsNullOrWhiteSpace(request.StorageSymbolCode))
        {
            instrumentId = new InstrumentId(storageCode);
        }

        var sourceLabel = Path.GetFileName(request.SourceFilePath);

        DelimitedParseResult parsed;
        if (string.Equals(profile.TargetKind, "bar", StringComparison.Ordinal))
        {
            parsed = _parser.ParseBars(profile, instrumentId, request.SourceFilePath, sourceLabel);
        }
        else
        {
            parsed = _parser.ParseTicks(profile, instrumentId, request.SourceFilePath, sourceLabel);
        }

        var issues = parsed.RowIssues.ToList();
        if (parsed.AcceptedRows == 0)
        {
            return BuildResult(parsed.AcceptedRows, parsed.RejectedRows, issues, null, 0);
        }

        if (string.Equals(profile.TargetKind, "bar", StringComparison.Ordinal))
        {
            var seriesReport = BarSeriesValidator.Validate(parsed.Bars);
            issues.AddRange(seriesReport.Issues.Select(i =>
                new CatalogValidationIssue(i.Code, i.Message, i.BarIndex)));
            if (seriesReport.Issues.Count > 0)
            {
                return BuildResult(parsed.AcceptedRows, parsed.RejectedRows, issues, null, 0);
            }

            var barType = new BarType(profile.BarType!);
            ParquetWriteResult write;
            if (string.IsNullOrEmpty(storageSourceId))
            {
                write = await _store.WriteBarsAsync(
                    parsed.Bars,
                    instrumentId,
                    barType,
                    sourceLabel,
                    profile.ProfileId,
                    request.SourceFilePath,
                    cancellationToken).ConfigureAwait(false);
            }
            else
            {
                write = await _store.MergeBarsAsync(
                    parsed.Bars,
                    instrumentId,
                    barType,
                    sourceLabel,
                    cancellationToken,
                    storageSourceId).ConfigureAwait(false);
            }

            return BuildResult(parsed.AcceptedRows, parsed.RejectedRows, issues, write.ParquetPath, write.ManifestVersion);
        }
        else
        {
            var seriesReport = TickSeriesValidator.Validate(parsed.Ticks);
            issues.AddRange(seriesReport.Issues.Select(i =>
                new CatalogValidationIssue(i.Code, i.Message, i.BarIndex)));
            if (seriesReport.Issues.Count > 0)
            {
                return BuildResult(parsed.AcceptedRows, parsed.RejectedRows, issues, null, 0);
            }

            ParquetWriteResult write;
            if (string.IsNullOrEmpty(storageSourceId))
            {
                write = await _store.WriteTicksAsync(
                    parsed.Ticks,
                    instrumentId,
                    sourceLabel,
                    profile.ProfileId,
                    request.SourceFilePath,
                    cancellationToken).ConfigureAwait(false);
            }
            else
            {
                write = await _store.MergeTicksAsync(
                    parsed.Ticks,
                    instrumentId,
                    sourceLabel,
                    cancellationToken,
                    storageSourceId).ConfigureAwait(false);
            }

            return BuildResult(parsed.AcceptedRows, parsed.RejectedRows, issues, write.ParquetPath, write.ManifestVersion);
        }
    }

    public IAsyncEnumerable<Bar> ReadBarsAsync(BarQuery query, CancellationToken cancellationToken) =>
        _store.ReadBarsAsync(query, cancellationToken);

    public IAsyncEnumerable<TradeTick> ReadTradesAsync(TradeQuery query, CancellationToken cancellationToken) =>
        _store.ReadTradesAsync(query, cancellationToken);

    public ParquetCatalogStore Store => _store;

    public Task<IReadOnlyList<Bar>> ReadAllBarsAsync(
        InstrumentId instrumentId,
        BarType barType,
        CancellationToken cancellationToken,
        string? storageSourceId = null) =>
        _store.ReadAllBarsAsync(instrumentId, barType, cancellationToken, storageSourceId);

    public Task<IReadOnlyList<TradeTick>> ReadAllTicksAsync(
        InstrumentId instrumentId,
        CancellationToken cancellationToken,
        string? storageSourceId = null) =>
        _store.ReadAllTicksAsync(instrumentId, cancellationToken, storageSourceId);

    public Task<ParquetWriteResult> MergeBarsAsync(
        IReadOnlyList<Bar> bars,
        InstrumentId instrumentId,
        BarType barType,
        string sourceLabel,
        CancellationToken cancellationToken,
        string? storageSourceId = null) =>
        _store.MergeBarsAsync(bars, instrumentId, barType, sourceLabel, cancellationToken, storageSourceId);

    public Task<ParquetWriteResult> MergeTicksAsync(
        IReadOnlyList<TradeTick> ticks,
        InstrumentId instrumentId,
        string sourceLabel,
        CancellationToken cancellationToken,
        string? storageSourceId = null) =>
        _store.MergeTicksAsync(ticks, instrumentId, sourceLabel, cancellationToken, storageSourceId);

    private static void ValidateImportRequest(CatalogImportRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.SourceFilePath) || !File.Exists(request.SourceFilePath))
        {
            throw new FileNotFoundException("Source file was not found.", request.SourceFilePath);
        }

        if (string.IsNullOrWhiteSpace(request.ProfilePath)
            && (string.IsNullOrWhiteSpace(request.ProfileId) || string.IsNullOrWhiteSpace(request.ImportProfilesDirectory)))
        {
            throw new InvalidOperationException("Provide ProfilePath or ProfileId with ImportProfilesDirectory.");
        }
    }

    private static MarketDataImportProfile ResolveProfile(CatalogImportRequest request) =>
        !string.IsNullOrWhiteSpace(request.ProfilePath)
            ? ImportProfileLoader.LoadFromFile(request.ProfilePath!)
            : ImportProfileLoader.LoadById(request.ImportProfilesDirectory!, request.ProfileId!);

    private static CatalogImportResult BuildResult(
        int accepted,
        int rejected,
        IReadOnlyList<CatalogValidationIssue> issues,
        string? parquetPath,
        int manifestVersion) =>
        new()
        {
            AcceptedRows = accepted,
            RejectedRows = rejected,
            ValidationReport = new CatalogImportValidationReport(issues),
            OutputParquetPath = parquetPath,
            DatasetManifestVersion = manifestVersion,
        };

    private static List<Bar> ParseLegacyBarLines(BarImportRequest request, string[] lines)
    {
        var bars = new List<Bar>();
        var start = 0;
        if (lines.Length > 0 && lines[0].StartsWith("start_ns", StringComparison.OrdinalIgnoreCase))
        {
            start = 1;
        }

        UtcNanoseconds? previousStart = null;
        for (var i = start; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i]))
            {
                continue;
            }

            var parts = lines[i].Split(',');
            if (parts.Length < 7)
            {
                throw new InvalidDataException($"Invalid bar CSV line: {lines[i]}");
            }

            var bar = new Bar
            {
                InstrumentId = request.InstrumentId,
                BarType = request.BarType,
                StartTimestamp = new UtcNanoseconds(long.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture)),
                EndTimestamp = new UtcNanoseconds(long.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture)),
                Open = new Price(decimal.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture)),
                High = new Price(decimal.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture)),
                Low = new Price(decimal.Parse(parts[4], System.Globalization.CultureInfo.InvariantCulture)),
                Close = new Price(decimal.Parse(parts[5], System.Globalization.CultureInfo.InvariantCulture)),
                Volume = new Quantity(decimal.Parse(parts[6], System.Globalization.CultureInfo.InvariantCulture)),
                IsClosed = true,
                Source = parts.Length > 7 ? parts[7] : request.SourceFilePath,
            };
            if (previousStart is not null && bar.StartTimestamp.Value < previousStart.Value.Value)
            {
                throw new InvalidDataException("Bar file is not in ascending time order.");
            }

            previousStart = bar.StartTimestamp;
            bars.Add(bar);
        }

        return bars;
    }
}