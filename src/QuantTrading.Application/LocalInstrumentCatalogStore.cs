namespace QuantTrading.Application;

using System.Text.Json;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Domain;

public sealed class LocalInstrumentCatalogStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    private readonly string _path;
    private readonly object _gate = new();

    public LocalInstrumentCatalogStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
    }

    public string PathOnDisk => _path;

    public IReadOnlyList<LocalCatalogInstrument> List()
    {
        lock (_gate)
        {
            return LoadUnlocked().Instruments;
        }
    }

    public LocalCatalogInstrument? TryGet(string instrumentId)
    {
        lock (_gate)
        {
            return LoadUnlocked().Instruments.FirstOrDefault(i =>
                string.Equals(i.InstrumentId, instrumentId, StringComparison.OrdinalIgnoreCase));
        }
    }

    public LocalCatalogInstrument UpsertTaifexFuture(
        string instrumentId,
        string name,
        string productPrefix,
        string contractMonthYyyyMm)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instrumentId);
        var adopted = new LocalCatalogInstrument
        {
            InstrumentId = instrumentId.Trim().ToUpperInvariant(),
            AssetClass = nameof(AssetClass.Future),
            BrokerSymbol = instrumentId.Trim().ToUpperInvariant(),
            Name = string.IsNullOrWhiteSpace(name) ? instrumentId : name.Trim(),
            Product = productPrefix,
            ContractMonth = contractMonthYyyyMm,
            Exchange = "TAIFEX",
            Continuous = false,
            Verified = false,
        };

        lock (_gate)
        {
            var doc = LoadUnlocked();
            doc.Instruments.RemoveAll(i =>
                string.Equals(i.InstrumentId, adopted.InstrumentId, StringComparison.OrdinalIgnoreCase));
            doc.Instruments.Add(adopted);
            SaveUnlocked(doc);
        }

        return adopted;
    }

    public LocalCatalogInstrument Adopt(FubonDirectoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var adopted = new LocalCatalogInstrument
        {
            InstrumentId = entry.InstrumentId,
            AssetClass = entry.AssetClass.ToString(),
            BrokerSymbol = entry.BrokerSymbol,
            Name = entry.Name,
            Product = entry.Product,
            ContractMonth = entry.ContractMonth,
            StrikePrice = entry.StrikePrice,
            CallPut = entry.CallPut,
            Exchange = entry.Exchange,
            EndDate = entry.EndDate,
            Continuous = entry.Continuous || entry.InstrumentId.Contains('!', StringComparison.Ordinal),
            Verified = false,
        };

        lock (_gate)
        {
            var doc = LoadUnlocked();
            doc.Instruments.RemoveAll(i =>
                string.Equals(i.InstrumentId, adopted.InstrumentId, StringComparison.OrdinalIgnoreCase));
            doc.Instruments.Add(adopted);
            SaveUnlocked(doc);
        }

        return adopted;
    }

    public FubonDirectoryEntry ToDirectoryEntry(LocalCatalogInstrument instrument)
    {
        var asset = Enum.TryParse<FubonQuoteAssetClass>(instrument.AssetClass, ignoreCase: true, out var parsed)
            ? parsed
            : FubonQuoteAssetClass.Future;
        return new FubonDirectoryEntry
        {
            InstrumentId = instrument.InstrumentId,
            AssetClass = asset,
            BrokerSymbol = instrument.BrokerSymbol,
            Name = instrument.Name,
            Product = instrument.Product,
            ContractMonth = instrument.ContractMonth,
            StrikePrice = instrument.StrikePrice,
            CallPut = instrument.CallPut,
            Exchange = instrument.Exchange,
            EndDate = instrument.EndDate,
            Continuous = instrument.Continuous,
        };
    }

    public bool IsStockOrOption(string instrumentId)
    {
        var local = TryGet(instrumentId);
        if (local is null)
        {
            return false;
        }

        return string.Equals(local.AssetClass, nameof(AssetClass.Stock), StringComparison.OrdinalIgnoreCase)
            || string.Equals(local.AssetClass, nameof(AssetClass.Option), StringComparison.OrdinalIgnoreCase)
            || string.Equals(local.AssetClass, nameof(FubonQuoteAssetClass.Stock), StringComparison.OrdinalIgnoreCase)
            || string.Equals(local.AssetClass, nameof(FubonQuoteAssetClass.Option), StringComparison.OrdinalIgnoreCase);
    }

    private LocalCatalogDocument LoadUnlocked()
    {
        if (!File.Exists(_path))
        {
            return new LocalCatalogDocument();
        }

        return JsonSerializer.Deserialize<LocalCatalogDocument>(File.ReadAllText(_path), JsonOptions)
            ?? new LocalCatalogDocument();
    }

    private void SaveUnlocked(LocalCatalogDocument doc)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(doc, JsonOptions));
    }
}

public sealed class LocalCatalogDocument
{
    public List<LocalCatalogInstrument> Instruments { get; set; } = [];
}

public sealed class LocalCatalogInstrument
{
    public required string InstrumentId { get; init; }

    public required string AssetClass { get; init; }

    public required string BrokerSymbol { get; init; }

    public required string Name { get; init; }

    public string? Product { get; init; }

    public string? ContractMonth { get; init; }

    public decimal? StrikePrice { get; init; }

    public string? CallPut { get; init; }

    public string? Exchange { get; init; }

    public string? EndDate { get; init; }

    public bool Continuous { get; init; }

    public bool Verified { get; init; }
}
