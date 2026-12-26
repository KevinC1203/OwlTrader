namespace QuantTrading.DataCatalog.Storage;

using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using Parquet;
using Parquet.Data;
using Parquet.Schema;
using QuantTrading.DataValidation;
using QuantTrading.Domain;

public sealed class ParquetCatalogStore
{
    private static readonly SemaphoreSlim ManifestGate = new(1, 1);
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> ParquetFileLocks = new(StringComparer.OrdinalIgnoreCase);
    private static readonly JsonSerializerOptions ManifestJsonOptions = new() { WriteIndented = true };
    private static readonly ParquetSchema BarSchema = new(
        new DataField<string>("instrument_id"),
        new DataField<string>("bar_type"),
        new DataField<long>("start_ns"),
        new DataField<long>("end_ns"),
        new DataField<string>("open"),
        new DataField<string>("high"),
        new DataField<string>("low"),
        new DataField<string>("close"),
        new DataField<string>("volume"),
        new DataField<string>("source"));

    private static readonly ParquetSchema TickSchema = new(
        new DataField<string>("instrument_id"),
        new DataField<long>("event_time_ns"),
        new DataField<long>("receive_time_ns"),
        new DataField<string>("price"),
        new DataField<string>("quantity"),
        new DataField<string>("source"));

    private readonly string _rootDirectory;

    public ParquetCatalogStore(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        _rootDirectory = Path.GetFullPath(rootDirectory);
    }

    public string RootDirectory => _rootDirectory;

    public string ManifestPath => Path.Combine(_rootDirectory, "catalog.manifest.json");

    public async Task<ParquetWriteResult> WriteBarsAsync(
        IReadOnlyList<Bar> bars,
        InstrumentId instrumentId,
        BarType barType,
        string sourceLabel,
        string? profileId,
        string sourceFilePath,
        CancellationToken cancellationToken,
        string? storageSourceId = null)
    {
        ArgumentNullException.ThrowIfNull(bars);
        var relativePath = BuildBarRelativePath(storageSourceId, instrumentId.Value, barType.Value);
        var fullPath = Path.Combine(_rootDirectory, relativePath);
        await ParquetFileLock(fullPath).WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await WriteBarsUnlockedAsync(
                bars,
                instrumentId,
                barType,
                sourceLabel,
                profileId,
                sourceFilePath,
                relativePath,
                fullPath,
                cancellationToken,
                storageSourceId).ConfigureAwait(false);
        }
        finally
        {
            ParquetFileLock(fullPath).Release();
        }
    }

    private async Task<ParquetWriteResult> WriteBarsUnlockedAsync(
        IReadOnlyList<Bar> bars,
        InstrumentId instrumentId,
        BarType barType,
        string sourceLabel,
        string? profileId,
        string sourceFilePath,
        string relativePath,
        string fullPath,
        CancellationToken cancellationToken,
        string? storageSourceId)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        var instrumentValues = bars.Select(_ => instrumentId.Value).ToArray();
        var barTypeValues = bars.Select(_ => barType.Value).ToArray();
        var startValues = bars.Select(b => b.StartTimestamp.Value).ToArray();
        var endValues = bars.Select(b => b.EndTimestamp.Value).ToArray();
        var openValues = bars.Select(b => b.Open.Value.ToString(CultureInfo.InvariantCulture)).ToArray();
        var highValues = bars.Select(b => b.High.Value.ToString(CultureInfo.InvariantCulture)).ToArray();
        var lowValues = bars.Select(b => b.Low.Value.ToString(CultureInfo.InvariantCulture)).ToArray();
        var closeValues = bars.Select(b => b.Close.Value.ToString(CultureInfo.InvariantCulture)).ToArray();
        var volumeValues = bars.Select(b => b.Volume.Value.ToString(CultureInfo.InvariantCulture)).ToArray();
        var sourceValues = bars.Select(_ => sourceLabel).ToArray();

        await WriteSchemaAsync(
            fullPath,
            BarSchema,
            cancellationToken,
            new DataColumn((DataField<string>)BarSchema.DataFields[0], instrumentValues),
            new DataColumn((DataField<string>)BarSchema.DataFields[1], barTypeValues),
            new DataColumn((DataField<long>)BarSchema.DataFields[2], startValues),
            new DataColumn((DataField<long>)BarSchema.DataFields[3], endValues),
            new DataColumn((DataField<string>)BarSchema.DataFields[4], openValues),
            new DataColumn((DataField<string>)BarSchema.DataFields[5], highValues),
            new DataColumn((DataField<string>)BarSchema.DataFields[6], lowValues),
            new DataColumn((DataField<string>)BarSchema.DataFields[7], closeValues),
            new DataColumn((DataField<string>)BarSchema.DataFields[8], volumeValues),
            new DataColumn((DataField<string>)BarSchema.DataFields[9], sourceValues)).ConfigureAwait(false);

        var sha = await ComputeSha256HexAsync(sourceFilePath, cancellationToken).ConfigureAwait(false);
        var minNs = bars.Count > 0 ? bars.Min(b => b.StartTimestamp.Value) : (long?)null;
        var maxNs = bars.Count > 0 ? bars.Max(b => b.EndTimestamp.Value) : (long?)null;
        var manifestVersion = await UpsertDatasetEntryAsync(
            new CatalogDatasetEntry
            {
                InstrumentId = instrumentId.Value,
                StorageSourceId = NormalizeStorageSourceId(storageSourceId),
                Kind = "bar",
                BarType = barType.Value,
                ParquetPath = NormalizeRelativePath(relativePath),
                RowCount = bars.Count,
                MinTimeNs = minNs,
                MaxTimeNs = maxNs,
                ProfileId = profileId,
                SourceSha256 = sha,
            },
            cancellationToken).ConfigureAwait(false);

        return new ParquetWriteResult(fullPath, manifestVersion);
    }

    private static SemaphoreSlim ParquetFileLock(string fullPath) =>
        ParquetFileLocks.GetOrAdd(Path.GetFullPath(fullPath), _ => new SemaphoreSlim(1, 1));

    public async Task<ParquetWriteResult> WriteTicksAsync(
        IReadOnlyList<TradeTick> ticks,
        InstrumentId instrumentId,
        string sourceLabel,
        string? profileId,
        string sourceFilePath,
        CancellationToken cancellationToken,
        string? storageSourceId = null)
    {
        ArgumentNullException.ThrowIfNull(ticks);
        var relativePath = BuildTickRelativePath(storageSourceId, instrumentId.Value);
        var fullPath = Path.Combine(_rootDirectory, relativePath);
        await ParquetFileLock(fullPath).WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await WriteTicksUnlockedAsync(
                ticks,
                instrumentId,
                sourceLabel,
                profileId,
                sourceFilePath,
                relativePath,
                fullPath,
                cancellationToken,
                storageSourceId).ConfigureAwait(false);
        }
        finally
        {
            ParquetFileLock(fullPath).Release();
        }
    }

    private async Task<ParquetWriteResult> WriteTicksUnlockedAsync(
        IReadOnlyList<TradeTick> ticks,
        InstrumentId instrumentId,
        string sourceLabel,
        string? profileId,
        string sourceFilePath,
        string relativePath,
        string fullPath,
        CancellationToken cancellationToken,
        string? storageSourceId)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        var instrumentValues = ticks.Select(_ => instrumentId.Value).ToArray();
        var eventValues = ticks.Select(t => t.EventTimestamp.Value).ToArray();
        var receiveValues = ticks.Select(t => t.ReceiveTimestamp.Value).ToArray();
        var priceValues = ticks.Select(t => t.Price.Value.ToString(CultureInfo.InvariantCulture)).ToArray();
        var quantityValues = ticks.Select(t => t.Quantity.Value.ToString(CultureInfo.InvariantCulture)).ToArray();
        var sourceValues = ticks.Select(_ => sourceLabel).ToArray();

        await WriteSchemaAsync(
            fullPath,
            TickSchema,
            cancellationToken,
            new DataColumn((DataField<string>)TickSchema.DataFields[0], instrumentValues),
            new DataColumn((DataField<long>)TickSchema.DataFields[1], eventValues),
            new DataColumn((DataField<long>)TickSchema.DataFields[2], receiveValues),
            new DataColumn((DataField<string>)TickSchema.DataFields[3], priceValues),
            new DataColumn((DataField<string>)TickSchema.DataFields[4], quantityValues),
            new DataColumn((DataField<string>)TickSchema.DataFields[5], sourceValues)).ConfigureAwait(false);

        var sha = await ComputeSha256HexAsync(sourceFilePath, cancellationToken).ConfigureAwait(false);
        var minNs = ticks.Count > 0 ? ticks.Min(t => t.EventTimestamp.Value) : (long?)null;
        var maxNs = ticks.Count > 0 ? ticks.Max(t => t.EventTimestamp.Value) : (long?)null;
        var manifestVersion = await UpsertDatasetEntryAsync(
            new CatalogDatasetEntry
            {
                InstrumentId = instrumentId.Value,
                StorageSourceId = NormalizeStorageSourceId(storageSourceId),
                Kind = "tick",
                ParquetPath = NormalizeRelativePath(relativePath),
                RowCount = ticks.Count,
                MinTimeNs = minNs,
                MaxTimeNs = maxNs,
                ProfileId = profileId,
                SourceSha256 = sha,
            },
            cancellationToken).ConfigureAwait(false);

        return new ParquetWriteResult(fullPath, manifestVersion);
    }

    public async IAsyncEnumerable<Bar> ReadBarsAsync(
        BarQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var path in ResolveBarReadPaths(query.StorageSourceId, query.InstrumentId.Value, query.BarType))
        {
            if (!File.Exists(path))
            {
                continue;
            }

            await foreach (var bar in ReadBarParquet(path, query, cancellationToken).ConfigureAwait(false))
            {
                yield return bar;
            }

            yield break;
        }
    }

    public async IAsyncEnumerable<TradeTick> ReadTradesAsync(
        TradeQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var path in ResolveTickReadPaths(query.StorageSourceId, query.InstrumentId.Value))
        {
            if (!File.Exists(path))
            {
                continue;
            }

            await foreach (var tick in ReadTickParquet(path, query, cancellationToken).ConfigureAwait(false))
            {
                yield return tick;
            }

            yield break;
        }
    }

    public string GetBarParquetPath(InstrumentId instrumentId, BarType barType) =>
        Path.Combine(_rootDirectory, "bars", instrumentId.Value, barType.Value, "data.parquet");

    public string GetTickParquetPath(InstrumentId instrumentId) =>
        Path.Combine(_rootDirectory, "ticks", instrumentId.Value, "data.parquet");

    public async Task<IReadOnlyList<Bar>> ReadAllBarsAsync(
        InstrumentId instrumentId,
        BarType barType,
        CancellationToken cancellationToken,
        string? storageSourceId = null)
    {
        var query = new BarQuery
        {
            InstrumentId = instrumentId,
            BarType = barType,
            StartInclusive = new UtcNanoseconds(0),
            EndExclusive = new UtcNanoseconds(long.MaxValue),
            StorageSourceId = storageSourceId,
        };
        var bars = new List<Bar>();
        await foreach (var bar in ReadBarsAsync(query, cancellationToken).ConfigureAwait(false))
        {
            bars.Add(bar);
        }

        return bars;
    }

    public async Task<IReadOnlyList<TradeTick>> ReadAllTicksAsync(
        InstrumentId instrumentId,
        CancellationToken cancellationToken,
        string? storageSourceId = null)
    {
        var query = new TradeQuery
        {
            InstrumentId = instrumentId,
            StartInclusive = new UtcNanoseconds(0),
            EndExclusive = new UtcNanoseconds(long.MaxValue),
            StorageSourceId = storageSourceId,
        };
        var ticks = new List<TradeTick>();
        await foreach (var tick in ReadTradesAsync(query, cancellationToken).ConfigureAwait(false))
        {
            ticks.Add(tick);
        }

        return ticks;
    }

    public async Task<ParquetWriteResult> ImportBarParquetFromFileAsync(
        string sourceParquetPath,
        InstrumentId instrumentId,
        BarType barType,
        string sourceLabel,
        string? storageSourceId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceParquetPath);
        if (!File.Exists(sourceParquetPath))
        {
            throw new FileNotFoundException("Parquet source file was not found.", sourceParquetPath);
        }

        var query = new BarQuery
        {
            InstrumentId = instrumentId,
            BarType = barType,
            StartInclusive = new UtcNanoseconds(0),
            EndExclusive = new UtcNanoseconds(long.MaxValue),
        };
        var bars = new List<Bar>();
        await foreach (var bar in ReadBarParquet(sourceParquetPath, query, cancellationToken).ConfigureAwait(false))
        {
            bars.Add(bar);
        }

        foreach (var bar in bars)
        {
            BarInvariants.Validate(bar);
        }

        return await MergeBarsAsync(bars, instrumentId, barType, sourceLabel, cancellationToken, storageSourceId)
            .ConfigureAwait(false);
    }

    public async Task<ParquetWriteResult> ImportTickParquetFromFileAsync(
        string sourceParquetPath,
        InstrumentId instrumentId,
        string sourceLabel,
        string? storageSourceId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceParquetPath);
        if (!File.Exists(sourceParquetPath))
        {
            throw new FileNotFoundException("Parquet source file was not found.", sourceParquetPath);
        }

        var query = new TradeQuery
        {
            InstrumentId = instrumentId,
            StartInclusive = new UtcNanoseconds(0),
            EndExclusive = new UtcNanoseconds(long.MaxValue),
        };
        var ticks = new List<TradeTick>();
        await foreach (var tick in ReadTickParquet(sourceParquetPath, query, cancellationToken).ConfigureAwait(false))
        {
            ticks.Add(tick);
        }

        return await MergeTicksAsync(ticks, instrumentId, sourceLabel, cancellationToken, storageSourceId)
            .ConfigureAwait(false);
    }

    public async Task<ParquetWriteResult> MergeBarsAsync(
        IReadOnlyList<Bar> incoming,
        InstrumentId instrumentId,
        BarType barType,
        string sourceLabel,
        CancellationToken cancellationToken,
        string? storageSourceId = null)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        var relativePath = BuildBarRelativePath(storageSourceId, instrumentId.Value, barType.Value);
        var writePath = Path.Combine(_rootDirectory, relativePath);
        await ParquetFileLock(writePath).WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var existing = await ReadAllBarsAsync(instrumentId, barType, cancellationToken, storageSourceId).ConfigureAwait(false);
            var merged = new Dictionary<long, Bar>();
            foreach (var bar in existing)
            {
                merged[bar.StartTimestamp.Value] = bar;
            }

            foreach (var bar in incoming)
            {
                merged[bar.StartTimestamp.Value] = bar;
            }

            var ordered = merged.Values.OrderBy(b => b.StartTimestamp.Value).ToList();
            return await WriteBarsUnlockedAsync(
                ordered,
                instrumentId,
                barType,
                sourceLabel,
                profileId: "merge",
                sourceFilePath: writePath,
                relativePath,
                writePath,
                cancellationToken,
                storageSourceId).ConfigureAwait(false);
        }
        finally
        {
            ParquetFileLock(writePath).Release();
        }
    }

    public async Task<ParquetWriteResult> MergeTicksAsync(
        IReadOnlyList<TradeTick> incoming,
        InstrumentId instrumentId,
        string sourceLabel,
        CancellationToken cancellationToken,
        string? storageSourceId = null)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        var relativePath = BuildTickRelativePath(storageSourceId, instrumentId.Value);
        var writePath = Path.Combine(_rootDirectory, relativePath);
        await ParquetFileLock(writePath).WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var existing = await ReadAllTicksAsync(instrumentId, cancellationToken, storageSourceId).ConfigureAwait(false);
            var merged = new Dictionary<string, TradeTick>(StringComparer.Ordinal);
            foreach (var tick in existing.Concat(incoming))
            {
                merged[TickKey(tick)] = tick;
            }

            var ordered = merged.Values
                .OrderBy(t => t.EventTimestamp.Value)
                .ThenBy(t => t.SourceSequence ?? 0)
                .ToList();
            return await WriteTicksUnlockedAsync(
                ordered,
                instrumentId,
                sourceLabel,
                profileId: "merge",
                sourceFilePath: writePath,
                relativePath,
                writePath,
                cancellationToken,
                storageSourceId).ConfigureAwait(false);
        }
        finally
        {
            ParquetFileLock(writePath).Release();
        }
    }

    private static string TickKey(TradeTick tick) =>
        tick.SourceSequence is { } serial
            ? $"{tick.EventTimestamp.Value}|s|{serial}"
            : $"{tick.EventTimestamp.Value}|p|{tick.Price.Value.ToString(CultureInfo.InvariantCulture)}|{tick.Quantity.Value.ToString(CultureInfo.InvariantCulture)}";

    private async Task<int> UpsertDatasetEntryAsync(CatalogDatasetEntry entry, CancellationToken cancellationToken)
    {
        await ManifestGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var manifest = await ReadManifestUnlockedAsync(cancellationToken).ConfigureAwait(false);
            manifest.Datasets.RemoveAll(d =>
                string.Equals(d.InstrumentId, entry.InstrumentId, StringComparison.Ordinal)
                && string.Equals(NormalizeStorageSourceId(d.StorageSourceId), NormalizeStorageSourceId(entry.StorageSourceId), StringComparison.Ordinal)
                && string.Equals(d.Kind, entry.Kind, StringComparison.Ordinal)
                && string.Equals(d.BarType, entry.BarType, StringComparison.Ordinal));
            manifest.Datasets.Add(entry);
            manifest.Version += 1;
            await WriteManifestUnlockedAsync(manifest, cancellationToken).ConfigureAwait(false);
            return manifest.Version;
        }
        finally
        {
            ManifestGate.Release();
        }
    }

    private async Task<CatalogManifestDocument> ReadManifestUnlockedAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(ManifestPath))
        {
            return new CatalogManifestDocument();
        }

        await using var read = new FileStream(
            ManifestPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);
        return await JsonSerializer.DeserializeAsync<CatalogManifestDocument>(read, cancellationToken: cancellationToken)
            .ConfigureAwait(false) ?? new CatalogManifestDocument();
    }

    private async Task WriteManifestUnlockedAsync(CatalogManifestDocument manifest, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_rootDirectory);
        var tempPath = ManifestPath + ".tmp";
        await using (var write = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await JsonSerializer.SerializeAsync(write, manifest, ManifestJsonOptions, cancellationToken).ConfigureAwait(false);
        }

        File.Move(tempPath, ManifestPath, overwrite: true);
    }

    private static async Task WriteSchemaAsync(
        string path,
        ParquetSchema schema,
        CancellationToken cancellationToken,
        params DataColumn[] columns)
    {
        await using var stream = File.Create(path);
        using var writer = await ParquetWriter.CreateAsync(schema, stream, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        using var group = writer.CreateRowGroup();
        foreach (var column in columns)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await group.WriteColumnAsync(column, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async IAsyncEnumerable<Bar> ReadBarParquet(
        string path,
        BarQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        using var reader = await ParquetReader.CreateAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var schema = reader.Schema;
        for (var groupIndex = 0; groupIndex < reader.RowGroupCount; groupIndex++)
        {
            using var group = reader.OpenRowGroupReader(groupIndex);
            var starts = await ReadLongColumnAsync(group, schema, "start_ns", cancellationToken).ConfigureAwait(false);
            var ends = await ReadLongColumnAsync(group, schema, "end_ns", cancellationToken).ConfigureAwait(false);
            var opens = await ReadStringColumnAsync(group, schema, "open", cancellationToken).ConfigureAwait(false);
            var highs = await ReadStringColumnAsync(group, schema, "high", cancellationToken).ConfigureAwait(false);
            var lows = await ReadStringColumnAsync(group, schema, "low", cancellationToken).ConfigureAwait(false);
            var closes = await ReadStringColumnAsync(group, schema, "close", cancellationToken).ConfigureAwait(false);
            var volumes = await ReadStringColumnAsync(group, schema, "volume", cancellationToken).ConfigureAwait(false);
            var sources = await ReadStringColumnAsync(group, schema, "source", cancellationToken).ConfigureAwait(false);
            var barTypes = await ReadStringColumnAsync(group, schema, "bar_type", cancellationToken).ConfigureAwait(false);

            for (var i = 0; i < starts.Length; i++)
            {
                if (starts[i] < query.StartInclusive.Value)
                {
                    continue;
                }

                if (starts[i] >= query.EndExclusive.Value)
                {
                    yield break;
                }

                if (!string.Equals(barTypes[i], query.BarType.Value, StringComparison.Ordinal))
                {
                    continue;
                }

                yield return new Bar
                {
                    InstrumentId = query.InstrumentId,
                    BarType = query.BarType,
                    StartTimestamp = new UtcNanoseconds(starts[i]),
                    EndTimestamp = new UtcNanoseconds(ends[i]),
                    Open = new Price(decimal.Parse(opens[i], CultureInfo.InvariantCulture)),
                    High = new Price(decimal.Parse(highs[i], CultureInfo.InvariantCulture)),
                    Low = new Price(decimal.Parse(lows[i], CultureInfo.InvariantCulture)),
                    Close = new Price(decimal.Parse(closes[i], CultureInfo.InvariantCulture)),
                    Volume = new Quantity(decimal.Parse(volumes[i], CultureInfo.InvariantCulture)),
                    IsClosed = true,
                    Source = sources[i],
                };
            }
        }
    }

    private static async IAsyncEnumerable<TradeTick> ReadTickParquet(
        string path,
        TradeQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        using var reader = await ParquetReader.CreateAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var schema = reader.Schema;
        for (var groupIndex = 0; groupIndex < reader.RowGroupCount; groupIndex++)
        {
            using var group = reader.OpenRowGroupReader(groupIndex);
            var events = await ReadLongColumnAsync(group, schema, "event_time_ns", cancellationToken).ConfigureAwait(false);
            var receives = await ReadLongColumnAsync(group, schema, "receive_time_ns", cancellationToken).ConfigureAwait(false);
            var prices = await ReadStringColumnAsync(group, schema, "price", cancellationToken).ConfigureAwait(false);
            var quantities = await ReadStringColumnAsync(group, schema, "quantity", cancellationToken).ConfigureAwait(false);

            for (var i = 0; i < events.Length; i++)
            {
                if (events[i] < query.StartInclusive.Value)
                {
                    continue;
                }

                if (events[i] >= query.EndExclusive.Value)
                {
                    yield break;
                }

                yield return new TradeTick
                {
                    InstrumentId = query.InstrumentId,
                    Price = new Price(decimal.Parse(prices[i], CultureInfo.InvariantCulture)),
                    Quantity = new Quantity(decimal.Parse(quantities[i], CultureInfo.InvariantCulture)),
                    EventTimestamp = new UtcNanoseconds(events[i]),
                    ReceiveTimestamp = new UtcNanoseconds(receives[i]),
                };
            }
        }
    }

    private static async Task<long[]> ReadLongColumnAsync(
        ParquetRowGroupReader group,
        ParquetSchema schema,
        string name,
        CancellationToken ct)
    {
        var field = schema.DataFields.First(f => string.Equals(f.Name, name, StringComparison.Ordinal));
        var column = await group.ReadColumnAsync((DataField)field, ct).ConfigureAwait(false);
        return ((long[])column.Data).ToArray();
    }

    private static async Task<string[]> ReadStringColumnAsync(
        ParquetRowGroupReader group,
        ParquetSchema schema,
        string name,
        CancellationToken ct)
    {
        var field = schema.DataFields.First(f => string.Equals(f.Name, name, StringComparison.Ordinal));
        var column = await group.ReadColumnAsync((DataField)field, ct).ConfigureAwait(false);
        return ((string[])column.Data).ToArray();
    }

    private static async Task<string> ComputeSha256HexAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string NormalizeRelativePath(string path) => path.Replace('\\', '/');

    private static string? NormalizeStorageSourceId(string? sourceId)
    {
        var normalized = CatalogDataSourceIds.Normalize(sourceId);
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    private static string BuildBarRelativePath(string? storageSourceId, string code, string barType)
    {
        var source = NormalizeStorageSourceId(storageSourceId);
        return string.IsNullOrEmpty(source)
            ? Path.Combine("bars", code, barType, "data.parquet")
            : Path.Combine("bars", source, code, barType, "data.parquet");
    }

    private static string BuildTickRelativePath(string? storageSourceId, string code)
    {
        var source = NormalizeStorageSourceId(storageSourceId);
        return string.IsNullOrEmpty(source)
            ? Path.Combine("ticks", code, "data.parquet")
            : Path.Combine("ticks", source, code, "data.parquet");
    }

    private IEnumerable<string> ResolveBarReadPaths(string? storageSourceId, string code, BarType barType)
    {
        var source = NormalizeStorageSourceId(storageSourceId);
        if (!string.IsNullOrEmpty(source))
        {
            var namespaced = Path.Combine(_rootDirectory, BuildBarRelativePath(source, code, barType.Value));
            if (File.Exists(namespaced))
            {
                yield return namespaced;
                yield break;
            }
        }

        var legacy = GetBarParquetPath(new InstrumentId(code), barType);
        yield return legacy;
    }

    private IEnumerable<string> ResolveTickReadPaths(string? storageSourceId, string code)
    {
        var source = NormalizeStorageSourceId(storageSourceId);
        if (!string.IsNullOrEmpty(source))
        {
            var namespaced = Path.Combine(_rootDirectory, BuildTickRelativePath(source, code));
            if (File.Exists(namespaced))
            {
                yield return namespaced;
                yield break;
            }
        }

        yield return GetTickParquetPath(new InstrumentId(code));
    }

    public IReadOnlyList<CatalogDatasetEntry> ListDatasetsForSlot(string storageSourceId, string code)
    {
        if (!File.Exists(ManifestPath))
        {
            return [];
        }

        var manifest = JsonSerializer.Deserialize<CatalogManifestDocument>(File.ReadAllText(ManifestPath))
            ?? new CatalogManifestDocument();
        var source = NormalizeStorageSourceId(storageSourceId);
        var sym = code.Trim();
        return manifest.Datasets
            .Where(d =>
                string.Equals(d.InstrumentId, sym, StringComparison.OrdinalIgnoreCase)
                && string.Equals(NormalizeStorageSourceId(d.StorageSourceId), source, StringComparison.OrdinalIgnoreCase))
            .OrderBy(d => d.Kind)
            .ThenBy(d => d.BarType ?? string.Empty)
            .ToList();
    }

    public async Task DeleteSlotDataAsync(
        string storageSourceId,
        string code,
        string kind,
        string? resolution,
        CancellationToken cancellationToken)
    {
        var source = NormalizeStorageSourceId(storageSourceId);
        var sym = code.Trim();
        string? relativePath = null;
        if (string.Equals(kind, "tick", StringComparison.OrdinalIgnoreCase))
        {
            relativePath = BuildTickRelativePath(source, sym);
        }
        else if (string.Equals(kind, "bar", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(resolution))
        {
            relativePath = BuildBarRelativePath(source, sym, resolution!);
        }
        else
        {
            throw new InvalidOperationException("Delete requires kind=tick or kind=bar with resolution.");
        }

        var fullPath = Path.Combine(_rootDirectory, relativePath);
        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
        }

        await ManifestGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var manifest = await ReadManifestUnlockedAsync(cancellationToken).ConfigureAwait(false);
            manifest.Datasets.RemoveAll(d =>
                string.Equals(d.InstrumentId, sym, StringComparison.OrdinalIgnoreCase)
                && string.Equals(NormalizeStorageSourceId(d.StorageSourceId), source, StringComparison.OrdinalIgnoreCase)
                && string.Equals(d.Kind, kind, StringComparison.OrdinalIgnoreCase)
                && (resolution is null
                    || string.Equals(d.BarType, resolution, StringComparison.OrdinalIgnoreCase)));
            manifest.Version += 1;
            await WriteManifestUnlockedAsync(manifest, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ManifestGate.Release();
        }

        TryDeleteEmptyParents(Path.GetDirectoryName(fullPath));
    }

    private static void TryDeleteEmptyParents(string? directory)
    {
        while (!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
        {
            if (Directory.EnumerateFileSystemEntries(directory).Any())
            {
                break;
            }

            Directory.Delete(directory);
            directory = Path.GetDirectoryName(directory);
        }
    }
}

public sealed record ParquetWriteResult(string ParquetPath, int ManifestVersion);