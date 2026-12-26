namespace QuantTrading.Charts.Settings;

using System.Text.Json;
using System.Text.Json.Serialization;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class SymbolDictionaryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;
    private readonly object _gate = new();
    private Dictionary<string, SymbolDictionaryEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

    public SymbolDictionaryStore(string repoRoot, string? dictionaryPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        _path = dictionaryPath ?? Path.Combine(repoRoot, "config", "symbol-dictionary.json");
        Reload();
    }

    public string DictionaryPath => _path;

    public void Reload()
    {
        lock (_gate)
        {
            if (!File.Exists(_path))
            {
                _entries = SymbolDictionaryDefaults.TaiwanFutures()
                    .ToDictionary(e => e.SymbolRoot, StringComparer.OrdinalIgnoreCase);
                Persist();
                return;
            }

            var root = JsonSerializer.Deserialize<FileRoot>(File.ReadAllText(_path), JsonOptions);
            _entries = (root?.Entries ?? [])
                .Where(e => !string.IsNullOrWhiteSpace(e.SymbolRoot))
                .ToDictionary(
                    e => e.SymbolRoot!.Trim().ToUpperInvariant(),
                    e => ToDomain(e),
                    StringComparer.OrdinalIgnoreCase);
            if (_entries.Count == 0)
            {
                foreach (var d in SymbolDictionaryDefaults.TaiwanFutures())
                {
                    _entries[d.SymbolRoot] = d;
                }

                Persist();
            }
        }
    }

    public IReadOnlyList<SymbolDictionaryEntry> List()
    {
        lock (_gate)
        {
            return _entries.Values.OrderBy(e => e.SymbolRoot, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    public SymbolDictionaryEntry? TryGet(string symbolRoot)
    {
        if (string.IsNullOrWhiteSpace(symbolRoot))
        {
            return null;
        }

        lock (_gate)
        {
            return _entries.TryGetValue(symbolRoot.Trim().ToUpperInvariant(), out var entry) ? entry : null;
        }
    }

    public void Save(SymbolDictionaryEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.SymbolRoot))
        {
            throw new InvalidDataException("SymbolRoot is required.");
        }

        if (entry.BigPointValue <= 0 || entry.MinMovement <= 0 || entry.PriceScaleDenominator <= 0)
        {
            throw new InvalidDataException("Invalid numeric fields in symbol dictionary entry.");
        }

        lock (_gate)
        {
            _entries[entry.SymbolRoot.Trim().ToUpperInvariant()] = entry with
            {
                SymbolRoot = entry.SymbolRoot.Trim().ToUpperInvariant(),
            };
            Persist();
        }
    }

    public void Delete(string symbolRoot)
    {
        var key = symbolRoot.Trim().ToUpperInvariant();
        lock (_gate)
        {
            if (!_entries.Remove(key))
            {
                throw new InvalidOperationException($"Symbol dictionary entry '{symbolRoot}' was not found.");
            }

            Persist();
        }
    }

    private void Persist()
    {
        var root = new FileRoot
        {
            Version = "1",
            Entries = _entries.Values.OrderBy(e => e.SymbolRoot, StringComparer.OrdinalIgnoreCase)
                .Select(FromDomain)
                .ToList(),
        };
        AtomicFileWriter.WriteAllText(_path, JsonSerializer.Serialize(root, JsonOptions));
    }

    private sealed class FileRoot
    {
        public string? Version { get; init; }

        public List<EntryDto>? Entries { get; init; }
    }

    private sealed class EntryDto
    {
        public string? SymbolRoot { get; init; }

        public string? DisplayName { get; init; }

        public string? AssetClass { get; init; }

        public string? Exchange { get; init; }

        public string? Currency { get; init; }

        public int PriceScaleDenominator { get; init; } = 1;

        public int MinMovement { get; init; } = 1;

        public decimal BigPointValue { get; init; }

        public string? SessionTimeZone { get; init; }

        public List<SymbolSettingsJson.SessionDto>? Sessions { get; init; }

        public string? ContractCodePrefix { get; init; }

        public string? MonthCodeScheme { get; init; }

        public string? YearFormat { get; init; }
    }

    private static SymbolDictionaryEntry ToDomain(EntryDto dto)
    {
        var monthSpecified = !string.IsNullOrWhiteSpace(dto.MonthCodeScheme);
        var yearSpecified = !string.IsNullOrWhiteSpace(dto.YearFormat);
        return ApplyFormatDefaults(
            new()
            {
                SymbolRoot = dto.SymbolRoot!.Trim().ToUpperInvariant(),
                DisplayName = dto.DisplayName,
                AssetClass = Enum.TryParse<SymbolAssetClass>(dto.AssetClass, ignoreCase: true, out var ac)
                    ? ac
                    : SymbolAssetClass.Futures,
                Exchange = string.IsNullOrWhiteSpace(dto.Exchange) ? "TAIFEX" : dto.Exchange.Trim().ToUpperInvariant(),
                Currency = string.IsNullOrWhiteSpace(dto.Currency) ? "TWD" : dto.Currency.Trim().ToUpperInvariant(),
                PriceScaleDenominator = dto.PriceScaleDenominator <= 0 ? 1 : dto.PriceScaleDenominator,
                MinMovement = dto.MinMovement <= 0 ? 1 : dto.MinMovement,
                BigPointValue = dto.BigPointValue,
                SessionTimeZone = string.IsNullOrWhiteSpace(dto.SessionTimeZone) ? "Asia/Taipei" : dto.SessionTimeZone,
                Sessions = (dto.Sessions ?? []).Select(SymbolSettingsJson.ToSession).ToList(),
                ContractCodePrefix = dto.ContractCodePrefix,
                MonthCodeScheme = FuturesContractFormatJson.ParseMonthCodeScheme(dto.MonthCodeScheme),
                YearFormat = FuturesContractFormatJson.ParseYearFormat(dto.YearFormat),
            },
            monthSpecified,
            yearSpecified);
    }

    private static SymbolDictionaryEntry ApplyFormatDefaults(
        SymbolDictionaryEntry entry,
        bool monthSchemeSpecified,
        bool yearFormatSpecified)
    {
        if (monthSchemeSpecified && yearFormatSpecified)
        {
            return entry;
        }

        var preset = SymbolDictionaryDefaults.TaiwanFutures()
            .FirstOrDefault(d => string.Equals(d.SymbolRoot, entry.SymbolRoot, StringComparison.OrdinalIgnoreCase));
        if (preset is null)
        {
            return entry;
        }

        return entry with
        {
            MonthCodeScheme = monthSchemeSpecified || entry.MonthCodeScheme is not FuturesMonthCodeScheme.Auto
                ? entry.MonthCodeScheme
                : preset.MonthCodeScheme,
            YearFormat = yearFormatSpecified || entry.YearFormat is not FuturesYearFormat.Auto
                ? entry.YearFormat
                : preset.YearFormat,
        };
    }

    private static EntryDto FromDomain(SymbolDictionaryEntry entry) => new()
    {
        SymbolRoot = entry.SymbolRoot,
        DisplayName = entry.DisplayName,
        AssetClass = entry.AssetClass.ToString(),
        Exchange = entry.Exchange,
        Currency = entry.Currency,
        PriceScaleDenominator = entry.PriceScaleDenominator,
        MinMovement = entry.MinMovement,
        BigPointValue = entry.BigPointValue,
        SessionTimeZone = entry.SessionTimeZone,
        Sessions = entry.Sessions.Select(SymbolSettingsJson.FromSession).ToList(),
        ContractCodePrefix = entry.ContractCodePrefix,
        MonthCodeScheme = FuturesContractFormatJson.FormatMonthCodeScheme(entry.MonthCodeScheme),
        YearFormat = FuturesContractFormatJson.FormatYearFormat(entry.YearFormat),
    };
}