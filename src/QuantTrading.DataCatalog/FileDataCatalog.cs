namespace QuantTrading.DataCatalog;

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using QuantTrading.Abstractions;
using QuantTrading.Domain;

[Obsolete("Use ParquetDataCatalog for authoritative Parquet storage.")]
public sealed class FileDataCatalog : IDataCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly DataCatalogOptions _options;

    public FileDataCatalog(DataCatalogOptions options) => _options = options;

    public async Task<IReadOnlyList<Instrument>> GetInstrumentsAsync(
        InstrumentQuery query,
        CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(_options.InstrumentsConfigPath);
        var doc = await JsonSerializer.DeserializeAsync<InstrumentsFile>(stream, JsonOptions, cancellationToken)
            .ConfigureAwait(false);
        if (doc?.Products is null)
        {
            throw new InvalidDataException($"Invalid instruments config: {_options.InstrumentsConfigPath}");
        }

        var instruments = new List<Instrument>();
        foreach (var product in doc.Products)
        {
            if (string.IsNullOrWhiteSpace(product.ProductCode))
            {
                continue;
            }

            var tick = product.TickTable?.OrderBy(t => t.FromPrice).FirstOrDefault()?.Tick ?? 1m;
            var instrument = new Instrument
            {
                Id = new InstrumentId(product.ProductCode),
                Symbol = product.ProductCode,
                Venue = new VenueId(doc.Exchange ?? "TAIFEX"),
                AssetClass = AssetClass.Future,
                Currency = product.Currency ?? "TWD",
                PricePrecision = 0,
                QuantityPrecision = 0,
                TickSize = new Price(tick),
                ContractMultiplier = product.Multiplier ?? 1,
                MinimumOrderQuantity = new Quantity(1),
                TradingCalendarId = new TradingCalendarId(doc.Exchange ?? "TAIFEX"),
                IsTradable = product.Verified ?? false,
                ProductFamily = product.ProductCode,
            };

            if (query.Venue is not null && instrument.Venue != query.Venue)
            {
                continue;
            }

            if (query.AssetClass is not null && instrument.AssetClass != query.AssetClass)
            {
                continue;
            }

            if (query.IsTradable is not null && instrument.IsTradable != query.IsTradable)
            {
                continue;
            }

            instruments.Add(instrument);
        }

        return instruments;
    }

    public async Task ImportBarsAsync(BarImportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var lines = await File.ReadAllLinesAsync(request.SourceFilePath, cancellationToken).ConfigureAwait(false);
        var bars = ParseBarLines(request, lines);
        var path = GetBarFilePath(request.InstrumentId, request.BarType);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var writer = new StreamWriter(path);
        await writer.WriteLineAsync("start_ns,end_ns,open,high,low,close,volume,source").ConfigureAwait(false);
        foreach (var bar in bars)
        {
            BarInvariants.Validate(bar);
            await writer.WriteLineAsync(string.Join(
                ',',
                bar.StartTimestamp.Value,
                bar.EndTimestamp.Value,
                bar.Open.Value.ToString(CultureInfo.InvariantCulture),
                bar.High.Value.ToString(CultureInfo.InvariantCulture),
                bar.Low.Value.ToString(CultureInfo.InvariantCulture),
                bar.Close.Value.ToString(CultureInfo.InvariantCulture),
                bar.Volume.Value.ToString(CultureInfo.InvariantCulture),
                bar.Source)).ConfigureAwait(false);
        }
    }

    public Task<CatalogImportResult> ImportFromProfileAsync(
        CatalogImportRequest request,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException("ImportFromProfileAsync requires ParquetDataCatalog.");

    public async IAsyncEnumerable<TradeTick> ReadTradesAsync(
        TradeQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        throw new NotSupportedException("ReadTradesAsync requires ParquetDataCatalog.");
#pragma warning disable CS0162
        yield break;
#pragma warning restore CS0162
    }

    public async IAsyncEnumerable<Bar> ReadBarsAsync(
        BarQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var path = GetBarFilePath(query.InstrumentId, query.BarType);
        if (!File.Exists(path))
        {
            yield break;
        }

        await foreach (var bar in ReadBarFile(path, query, cancellationToken).ConfigureAwait(false))
        {
            yield return bar;
        }
    }

    private string GetBarFilePath(InstrumentId instrumentId, BarType barType) =>
        Path.Combine(_options.RootDirectory, "bars", instrumentId.Value, $"{barType.Value}.csv");

    private static List<Bar> ParseBarLines(BarImportRequest request, string[] lines)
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

            var bar = ParseBarCsvLine(request, lines[i]);
            if (previousStart is not null && bar.StartTimestamp.Value < previousStart.Value.Value)
            {
                throw new InvalidDataException("Bar file is not in ascending time order.");
            }

            previousStart = bar.StartTimestamp;
            bars.Add(bar);
        }

        return bars;
    }

    private static Bar ParseBarCsvLine(BarImportRequest request, string line)
    {
        var parts = line.Split(',');
        if (parts.Length < 7)
        {
            throw new InvalidDataException($"Invalid bar CSV line: {line}");
        }

        return new Bar
        {
            InstrumentId = request.InstrumentId,
            BarType = request.BarType,
            StartTimestamp = new UtcNanoseconds(long.Parse(parts[0], CultureInfo.InvariantCulture)),
            EndTimestamp = new UtcNanoseconds(long.Parse(parts[1], CultureInfo.InvariantCulture)),
            Open = new Price(decimal.Parse(parts[2], CultureInfo.InvariantCulture)),
            High = new Price(decimal.Parse(parts[3], CultureInfo.InvariantCulture)),
            Low = new Price(decimal.Parse(parts[4], CultureInfo.InvariantCulture)),
            Close = new Price(decimal.Parse(parts[5], CultureInfo.InvariantCulture)),
            Volume = new Quantity(decimal.Parse(parts[6], CultureInfo.InvariantCulture)),
            IsClosed = true,
            Source = parts.Length > 7 ? parts[7] : request.SourceFilePath,
        };
    }

    private static async IAsyncEnumerable<Bar> ReadBarFile(
        string path,
        BarQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        using var reader = new StreamReader(stream);
        var headerSkipped = false;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                yield break;
            }

            if (!headerSkipped && line.StartsWith("start_ns", StringComparison.OrdinalIgnoreCase))
            {
                headerSkipped = true;
                continue;
            }

            headerSkipped = true;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var bar = ParseBarCsvLine(
                new BarImportRequest
                {
                    InstrumentId = query.InstrumentId,
                    BarType = query.BarType,
                    SourceFilePath = path,
                    TimestampConvention = "start",
                },
                line);
            if (bar.StartTimestamp.Value < query.StartInclusive.Value)
            {
                continue;
            }

            if (bar.StartTimestamp.Value >= query.EndExclusive.Value)
            {
                yield break;
            }

            yield return bar;
        }
    }

    private sealed class InstrumentsFile
    {
        public string? Exchange { get; init; }

        public List<ProductEntry>? Products { get; init; }
    }

    private sealed class ProductEntry
    {
        public string? ProductCode { get; init; }

        public bool? Verified { get; init; }

        public decimal? Multiplier { get; init; }

        public string? Currency { get; init; }

        public List<TickEntry>? TickTable { get; init; }
    }

    private sealed class TickEntry
    {
        public decimal FromPrice { get; init; }

        public decimal Tick { get; init; }
    }
}