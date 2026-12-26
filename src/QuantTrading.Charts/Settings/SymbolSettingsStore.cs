namespace QuantTrading.Charts.Settings;

using System.Text.Json;
using QuantTrading.Abstractions;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.Domain;
using QuantTrading.Strategy.Execution;
using QuantTrading.TradingCalendar;

public sealed class SymbolSettingsStore
{
    private readonly string _instrumentsPath;
    private readonly string _customPath;
    private readonly SymbolDictionaryStore? _dictionary;
    private readonly TaifexHolidayCalendar _holidays;
    private readonly TaifexContractRollover? _taifexRollover;
    private readonly object _gate = new();
    private Dictionary<string, SymbolDefinition> _bySymbol = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, SymbolSourceMapping> _sourceMappings = new(StringComparer.OrdinalIgnoreCase);

    public SymbolSettingsStore(
        string repoRoot,
        string? instrumentsPath,
        TaifexHolidayCalendar holidays,
        TaifexContractRollover? taifexRollover = null,
        string? customSymbolsPath = null,
        SymbolDictionaryStore? dictionaryStore = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        _holidays = holidays;
        _taifexRollover = taifexRollover;
        _instrumentsPath = instrumentsPath
            ?? Path.Combine(repoRoot, "config", "instruments.taifex.json");
        if (!File.Exists(_instrumentsPath))
        {
            _instrumentsPath = Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json");
        }

        _customPath = customSymbolsPath ?? Path.Combine(repoRoot, "config", "symbols.custom.json");
        _dictionary = dictionaryStore;
        Reload();
    }

    public string CustomSymbolsPath => _customPath;

    public SymbolDictionaryStore? Dictionary => _dictionary;

    public SymbolContinuousContractResolver CreateContinuousResolver(Abstractions.IDataCatalog? metricsCatalog = null) =>
        new(
            _holidays,
            _taifexRollover,
            LoadMarketDataPrefixes(),
            metricsCatalog is null
                ? null
                : Backtest.BarHistorical.ContinuousContractDailyMetricsLoader.Create(metricsCatalog));

    public (string StorageSourceId, string SymbolCode)? TryResolveBarStorageSlot(string symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return null;
        }

        var key = symbol.Trim().ToUpperInvariant();
        lock (_gate)
        {
            if (!_bySymbol.ContainsKey(key) && !_sourceMappings.ContainsKey(key))
            {
                return null;
            }

            var def = _bySymbol.GetValueOrDefault(key);
            var mapping = GetEffectiveSourceMappingUnlocked(key);
            var sourceId = QuoteManagerEffectiveSource.ResolveEffectiveStorageSourceId(def, mapping);
            var code = QuoteManagerEffectiveSource.ResolveStorageCode(def, mapping, key, sourceId);
            return (sourceId, code);
        }
    }

    /// <summary>
    /// Live quote persistence for continuous symbols targets the active monthly contract in the same storage source
    /// (never the continuous/root slot) so stitched history is not shadowed by a few live bars.
    /// </summary>
    public (string StorageSourceId, string SymbolCode)? TryResolveLiveQuotePersistenceSlot(
        string symbol,
        DateTimeOffset asOfUtc,
        Abstractions.IDataCatalog? metricsCatalog = null)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return null;
        }

        var def = TryGet(symbol.Trim());
        if (def is not { IsContinuous: true })
        {
            return TryResolveBarStorageSlot(symbol);
        }

        var storageSlot = TryResolveBarStorageSlot(symbol);
        var active = CreateContinuousResolver(metricsCatalog).ResolveActiveContract(def, asOfUtc);
        var sourceId = storageSlot?.StorageSourceId;
        if (string.IsNullOrWhiteSpace(sourceId))
        {
            sourceId = CatalogDataSourceIds.Normalize(def.StorageSourceId);
        }

        if (string.IsNullOrWhiteSpace(sourceId))
        {
            sourceId = CatalogDataSourceIds.Taifex;
        }
        var code = active.BrokerMarketDataSymbol ?? active.CanonicalContractId;
        if (string.IsNullOrWhiteSpace(code))
        {
            return storageSlot;
        }

        return (sourceId, code.Trim().ToUpperInvariant());
    }

    public TaifexInstrumentSpecificationSource? TryCreateInstrumentSpecifications()
    {
        if (!File.Exists(_instrumentsPath))
        {
            return null;
        }

        try
        {
            return TaifexInstrumentSpecificationSource.LoadFromFile(_instrumentsPath);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Maps a non-continuous canonical/product root to the active internal outright contract.</summary>
    public string? TryResolveFrontMonthOutright(string logicalSymbol, DateTimeOffset asOfUtc, string adapterId = "fubon")
    {
        if (_taifexRollover is null || string.IsNullOrWhiteSpace(logicalSymbol))
        {
            return null;
        }

        var symbol = logicalSymbol.Trim();
        var def = TryGet(symbol);
        var specs = TryCreateInstrumentSpecifications();
        Func<string, SymbolDictionaryEntry?>? dictLookup = _dictionary is null ? null : _dictionary.TryGet;
        var mapper = CreateCanonicalMapper();
        var execMapped = !string.IsNullOrWhiteSpace(def?.ExecutionSymbol)
            ? def.ExecutionSymbol
            : mapper.TryResolveExecutionSymbol(symbol, adapterId);
        if (!string.IsNullOrWhiteSpace(execMapped)
            && TaiwanFuturesExecutableInstrument.TryNormalizeToCanonicalOutright(
                execMapped,
                asOfUtc,
                out var fromExec,
                def,
                dictLookup,
                specs))
        {
            return fromExec;
        }

        if (TaiwanFuturesExecutableInstrument.TryNormalizeToCanonicalOutright(
                symbol,
                asOfUtc,
                out var fromSymbol,
                def,
                dictLookup,
                specs))
        {
            return fromSymbol;
        }

        var product = ResolveTaifexProductRoot(symbol, execMapped);
        def ??= TryGet(product);
        var sessions = def?.Sessions ?? [];
        var tz = def?.SessionTimeZone ?? "Asia/Taipei";
        var tradingDay = CustomSessionFilter.GetTradingDate(asOfUtc, sessions, tz, _holidays);
        var expiry = _taifexRollover.SelectFrontMonthExpiry(product, tradingDay);
        return expiry is null ? null : $"{product}-{expiry}";
    }

    public ICanonicalSymbolMapper CreateCanonicalMapper()
    {
        lock (_gate)
        {
            var entries = new List<(string Canonical, SymbolSourceMapping Mapping)>();
            foreach (var sym in _bySymbol.Keys)
            {
                entries.Add((sym, GetEffectiveSourceMappingUnlocked(sym)));
            }

            foreach (var key in _sourceMappings.Keys)
            {
                if (_bySymbol.ContainsKey(key))
                {
                    continue;
                }

                entries.Add((key, _sourceMappings[key]));
            }

            return new CanonicalSymbolMapper(TryGet, TryGetStoredSourceMapping, entries);
        }
    }

    public void Reload()
    {
        lock (_gate)
        {
            var merged = new Dictionary<string, SymbolDefinition>(StringComparer.OrdinalIgnoreCase);
            foreach (var builtIn in LoadBuiltInFromInstruments())
            {
                merged[builtIn.Symbol] = builtIn;
            }

            foreach (var custom in LoadCustomFile())
            {
                merged[custom.Symbol] = custom with { IsBuiltIn = false };
            }

            _sourceMappings = LoadSourceMappingsFromCustomFile();
            _bySymbol = merged;
            ApplyEffectiveStorageSourceIdsUnlocked();
        }
    }

    public IReadOnlyList<SymbolDefinition> List() =>
        _bySymbol.Values.OrderBy(s => s.Symbol, StringComparer.OrdinalIgnoreCase).ToList();

    public SymbolDefinition? TryGet(string symbol) =>
        _bySymbol.TryGetValue(symbol.Trim(), out var def) ? def : null;

    public SymbolDefinition GetRequired(string symbol) =>
        TryGet(symbol) ?? throw new KeyNotFoundException($"Symbol '{symbol}' was not found.");

    public SymbolSourceMapping GetEffectiveSourceMapping(string symbol)
    {
        lock (_gate)
        {
            return GetEffectiveSourceMappingUnlocked(symbol);
        }
    }

    public SymbolSourceMapping? TryGetStoredSourceMapping(string symbol)
    {
        lock (_gate)
        {
            return _sourceMappings.TryGetValue(symbol.Trim(), out var mapping) ? mapping : null;
        }
    }

    public void SaveSourceMapping(string symbol, SymbolSourceMapping mapping)
    {
        var key = symbol.Trim().ToUpperInvariant();
        if (key.Length == 0)
        {
            throw new InvalidDataException("Symbol is required.");
        }

        lock (_gate)
        {
            _sourceMappings[key] = QuoteManagerEffectiveSource.ToSingleSourceMapping(TryGet(key), mapping, key);
            PersistCustom();
        }
    }

    public void DeleteSourceMapping(string symbol)
    {
        var key = symbol.Trim();
        lock (_gate)
        {
            if (!_sourceMappings.Remove(key))
            {
                throw new InvalidOperationException($"Source mapping for '{symbol}' was not found.");
            }

            PersistCustom();
        }
    }

    public SymbolSourceMapping ApplyTaiwanFuturesPreset(string symbol)
    {
        var key = symbol.Trim().ToUpperInvariant();
        var def = TryGet(key);
        var preset = TaiwanFuturesSourceMappingDefaults.ResolveForSymbol(key, def);
        SaveSourceMapping(key, preset);
        return preset;
    }

    public void SaveCustom(SymbolDefinition symbol)
    {
        if (symbol.IsBuiltIn)
        {
            throw new InvalidOperationException($"Built-in symbol {symbol.Symbol} cannot be overwritten via custom store.");
        }

        var enriched = EnrichFromDictionary(symbol);
        Validate(enriched);
        lock (_gate)
        {
            _bySymbol[enriched.Symbol] = enriched with { IsBuiltIn = false };
            PersistCustom();
        }
    }

    public SymbolDefinition EnrichFromDictionary(SymbolDefinition symbol)
    {
        var root = string.IsNullOrWhiteSpace(symbol.SymbolRoot)
            ? symbol.IsContinuous && symbol.ContinuousConfig is not null
                ? symbol.ContinuousConfig.RootSymbol
                : QuoteManagerSymbolParser.InferSymbolRoot(symbol.Symbol)
            : symbol.SymbolRoot!.Trim().ToUpperInvariant();
        var dict = _dictionary?.TryGet(root);
        return QuoteManagerEffectiveSource.ApplyDictionaryAndRoot(symbol with { SymbolRoot = root }, dict);
    }

    public int ImportSymbolList(IReadOnlyList<SymbolListImportRow> rows, string defaultSourceId = "custom")
    {
        _ = SymbolListImportValidation.ResolveDataSource(null, defaultSourceId);
        var prepared = new List<SymbolDefinition>();
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.SymbolName))
            {
                continue;
            }

            prepared.Add(PrepareImportRow(row, defaultSourceId));
        }

        lock (_gate)
        {
            foreach (var enriched in prepared)
            {
                AssertImportStorageSourcePolicy(enriched);
            }

            foreach (var enriched in prepared)
            {
                _bySymbol[enriched.Symbol] = enriched with { IsBuiltIn = false };
            }

            PersistCustom();
        }

        return prepared.Count;
    }

    private SymbolDefinition PrepareImportRow(SymbolListImportRow row, string defaultSourceId)
    {
        SymbolListImportValidation.ValidateSymbolNameOrThrow(row.SymbolName!);
        var symbol = row.SymbolName!.Trim().ToUpperInvariant();
        var source = SymbolListImportValidation.ResolveDataSource(row.DataSource, defaultSourceId);
        var root = string.IsNullOrWhiteSpace(row.SymbolRoot)
            ? QuoteManagerSymbolParser.InferSymbolRoot(symbol)
            : row.SymbolRoot!.Trim().ToUpperInvariant();
        var dict = _dictionary?.TryGet(root);
        var def = new SymbolDefinition
        {
            Symbol = symbol,
            DisplayName = row.DisplayName,
            Exchange = string.Empty,
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 0,
            Currency = "TWD",
            StorageSourceId = source,
            SymbolRoot = root,
            ExecutionSymbol = row.ExecutionSymbol,
        };
        def = SymbolListImportDefaults.ApplyWhenDictionaryMissing(def, dict);
        var enriched = EnrichFromDictionary(def);
        Validate(enriched);
        if (TryGetBuiltIn(symbol) is not null)
        {
            throw new InvalidDataException($"Symbol '{symbol}' is built-in and cannot be imported from a list.");
        }

        return enriched;
    }

    private void AssertImportStorageSourcePolicy(SymbolDefinition incoming)
    {
        if (!_bySymbol.TryGetValue(incoming.Symbol, out var existing) || existing.IsBuiltIn)
        {
            return;
        }

        var existingSource = ResolveEffectiveStorageSourceId(existing);
        var incomingSource = CatalogDataSourceIds.Normalize(incoming.StorageSourceId ?? CatalogDataSourceIds.Custom);
        if (!string.Equals(existingSource, incomingSource, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"Symbol '{incoming.Symbol}' already uses storage source '{existingSource}'; import requested '{incomingSource}'. "
                + "Change the data source in the editor instead of re-importing with a different source.");
        }
    }

    private string ResolveEffectiveStorageSourceId(SymbolDefinition definition) =>
        QuoteManagerEffectiveSource.ResolveEffectiveStorageSourceId(
            definition,
            GetEffectiveSourceMappingUnlocked(definition.Symbol));

    private void ApplyEffectiveStorageSourceIdsUnlocked()
    {
        foreach (var key in _bySymbol.Keys.ToList())
        {
            var def = _bySymbol[key];
            if (!string.IsNullOrWhiteSpace(def.StorageSourceId))
            {
                _bySymbol[key] = def with
                {
                    StorageSourceId = CatalogDataSourceIds.Normalize(def.StorageSourceId),
                };
                continue;
            }

            var sourceId = ResolveEffectiveStorageSourceId(def);
            _bySymbol[key] = def with { StorageSourceId = sourceId };
        }
    }

    public void DeleteCustom(string symbol)
    {
        var key = symbol.Trim();
        lock (_gate)
        {
            if (!_bySymbol.TryGetValue(key, out var existing) || existing.IsBuiltIn)
            {
                throw new InvalidOperationException($"Custom symbol '{symbol}' was not found.");
            }

            _bySymbol.Remove(key);
            if (TryGetBuiltIn(key) is { } builtIn)
            {
                _bySymbol[key] = builtIn;
            }

            PersistCustom();
        }
    }

    public static void Validate(SymbolDefinition symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol.Symbol))
        {
            throw new InvalidDataException("Symbol is required.");
        }

        if (symbol.PriceScaleDenominator <= 0)
        {
            throw new InvalidDataException("PriceScaleDenominator must be positive.");
        }

        if (symbol.MinMovement <= 0)
        {
            throw new InvalidDataException("MinMovement must be positive.");
        }

        if (symbol.BigPointValue <= 0)
        {
            throw new InvalidDataException("BigPointValue must be positive.");
        }

        if (symbol.IsContinuous && symbol.ContinuousConfig is null)
        {
            throw new InvalidDataException("ContinuousConfig is required when IsContinuous is true.");
        }

        if (symbol.IsContinuous)
        {
            var root = symbol.SymbolRoot
                ?? symbol.ContinuousConfig?.RootSymbol
                ?? QuoteManagerSymbolParser.InferSymbolRoot(symbol.Symbol);
            CustomFuturesSymbolRootValidation.ValidateOrThrow(root);
            if (symbol.ContinuousConfig!.ContractRankNearest < 1)
            {
                throw new InvalidDataException("ContractRankNearest must be >= 1.");
            }

            if (symbol.ContinuousConfig.TradingDaysPriorToExpiration is < 0 or > 99)
            {
                throw new InvalidDataException("TradingDaysPriorToExpiration must be 0–99.");
            }

            if (symbol.ContinuousConfig.OffsetMonthsPrior is < 0 or > 9)
            {
                throw new InvalidDataException("OffsetMonthsPrior must be 0–9.");
            }

            if (symbol.ContinuousConfig.DaysOfHigher is < 1 or > 9)
            {
                throw new InvalidDataException("DaysOfHigher must be 1–9.");
            }
        }
    }

    private void PersistCustom()
    {
        var custom = _bySymbol.Values.Where(s => !s.IsBuiltIn).Select(SymbolSettingsJson.FromDomain).ToList();
        var mappings = _sourceMappings
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new SymbolSettingsJson.SourceMappingEntryDto
            {
                Symbol = kv.Key,
                Mapping = SymbolSettingsJson.FromSourceMapping(kv.Value),
            })
            .ToList();
        var root = new SymbolSettingsJson.FileRoot
        {
            Version = "1",
            Symbols = custom,
            SourceMappings = mappings.Count > 0 ? mappings : null,
        };
        var json = JsonSerializer.Serialize(root, SymbolSettingsJson.Options);
        AtomicFileWriter.WriteAllText(_customPath, json);
    }

    private SymbolSourceMapping GetEffectiveSourceMappingUnlocked(string symbol)
    {
        var key = symbol.Trim();
        if (_sourceMappings.TryGetValue(key, out var stored))
        {
            return QuoteManagerEffectiveSource.ToSingleSourceMapping(_bySymbol.GetValueOrDefault(key), stored);
        }

        var def = _bySymbol.GetValueOrDefault(key);
        if (IsCustomOnlyStoragePartition(def))
        {
            return QuoteManagerEffectiveSource.ToSingleSourceMapping(def, new SymbolSourceMapping());
        }

        var legacy = TaiwanFuturesSourceMappingDefaults.ResolveForSymbol(key, def);
        return QuoteManagerEffectiveSource.ToSingleSourceMapping(def, legacy);
    }

    private static bool IsCustomOnlyStoragePartition(SymbolDefinition? def) =>
        !string.IsNullOrWhiteSpace(def?.StorageSourceId)
        && string.Equals(
            CatalogDataSourceIds.Normalize(def.StorageSourceId),
            CatalogDataSourceIds.Custom,
            StringComparison.OrdinalIgnoreCase);

    private static string ResolveTaifexProductRoot(string symbol, string? execMapped)
    {
        if (TaiwanFuturesExecutableInstrument.IsExplicitCanonicalOutright(symbol)
            && TaiwanFuturesExecutableInstrument.TryParseCanonicalOutright(symbol, out var product, out _))
        {
            return product;
        }

        if (!string.IsNullOrWhiteSpace(execMapped)
            && TaiwanFuturesExecutableInstrument.IsBrokerMonthContract(execMapped))
        {
            return QuoteManagerSymbolParser.Parse(execMapped).SymbolRoot;
        }

        return ContinuousContractResolver.MapToProductCode(execMapped ?? symbol);
    }

    private IEnumerable<SymbolDefinition> LoadCustomFile()
    {
        if (!File.Exists(_customPath))
        {
            return [];
        }

        var root = JsonSerializer.Deserialize<SymbolSettingsJson.FileRoot>(
            File.ReadAllText(_customPath),
            SymbolSettingsJson.Options);
        return (root?.Symbols ?? [])
            .Select(s => SymbolSettingsJson.ToDomain(s, builtIn: false));
    }

    private Dictionary<string, SymbolSourceMapping> LoadSourceMappingsFromCustomFile()
    {
        var map = new Dictionary<string, SymbolSourceMapping>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(_customPath))
        {
            return map;
        }

        var root = JsonSerializer.Deserialize<SymbolSettingsJson.FileRoot>(
            File.ReadAllText(_customPath),
            SymbolSettingsJson.Options);
        foreach (var entry in root?.SourceMappings ?? [])
        {
            if (string.IsNullOrWhiteSpace(entry.Symbol))
            {
                continue;
            }

            map[entry.Symbol.Trim().ToUpperInvariant()] = SymbolSettingsJson.ToSourceMapping(entry.Mapping);
        }

        return map;
    }

    private IEnumerable<SymbolDefinition> LoadBuiltInFromInstruments()
    {
        if (!File.Exists(_instrumentsPath))
        {
            return [];
        }

        using var stream = File.OpenRead(_instrumentsPath);
        using var doc = JsonDocument.Parse(stream);
        var exchange = doc.RootElement.TryGetProperty("exchange", out var ex)
            ? ex.GetString() ?? "TAIFEX"
            : "TAIFEX";
        var tz = doc.RootElement.TryGetProperty("timezone", out var tzEl)
            ? tzEl.GetString() ?? "Asia/Taipei"
            : "Asia/Taipei";
        var list = new List<SymbolDefinition>();
        if (!doc.RootElement.TryGetProperty("products", out var products) || products.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (var product in products.EnumerateArray())
        {
            if (!product.TryGetProperty("productCode", out var codeEl))
            {
                continue;
            }

            var code = codeEl.GetString();
            if (string.IsNullOrWhiteSpace(code))
            {
                continue;
            }

            var name = product.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : code;
            var tick = ResolveMinTick(product);
            var multiplier = product.TryGetProperty("multiplier", out var multEl) && multEl.TryGetDecimal(out var mult)
                ? mult
                : 1m;
            var currency = product.TryGetProperty("currency", out var curEl) ? curEl.GetString() ?? "TWD" : "TWD";
            var sessions = BuildTaifexSessions(product, tz);
            var mdPrefix = product.TryGetProperty("brokerSymbols", out var brokerEl)
                && brokerEl.TryGetProperty("marketData", out var mdEl)
                ? mdEl.GetString()
                : null;
            list.Add(new SymbolDefinition
            {
                Symbol = code,
                DisplayName = name,
                AssetClass = SymbolAssetClass.Futures,
                Exchange = exchange,
                PriceScaleDenominator = tick.denominator,
                MinMovement = tick.minMovement,
                BigPointValue = multiplier,
                Currency = currency,
                SessionTimeZone = tz,
                Sessions = sessions,
                IsContinuous = false,
                IsBuiltIn = true,
                StorageSourceId = CatalogDataSourceIds.Taifex,
            });
            _ = mdPrefix;
        }

        return list;
    }

    private SymbolDefinition? TryGetBuiltIn(string symbol)
    {
        foreach (var builtIn in LoadBuiltInFromInstruments())
        {
            if (string.Equals(builtIn.Symbol, symbol, StringComparison.OrdinalIgnoreCase))
            {
                return builtIn;
            }
        }

        return null;
    }

    private IReadOnlyDictionary<string, string> LoadMarketDataPrefixes()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(_instrumentsPath))
        {
            return map;
        }

        using var stream = File.OpenRead(_instrumentsPath);
        using var doc = JsonDocument.Parse(stream);
        if (!doc.RootElement.TryGetProperty("products", out var products))
        {
            return map;
        }

        foreach (var product in products.EnumerateArray())
        {
            var code = product.TryGetProperty("productCode", out var codeEl) ? codeEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(code))
            {
                continue;
            }

            if (product.TryGetProperty("brokerSymbols", out var brokerEl)
                && brokerEl.TryGetProperty("marketData", out var mdEl))
            {
                var prefix = mdEl.GetString();
                if (!string.IsNullOrWhiteSpace(prefix))
                {
                    map[code] = prefix;
                }
            }
        }

        return map;
    }

    private static IReadOnlyList<TradingSessionRule> BuildTaifexSessions(JsonElement product, string tz)
    {
        _ = product;
        _ = tz;
        return TradingCalendar.SymbolSessionTemplates.Resolve(TradingCalendar.SymbolSessionTemplates.TaifexDayNight);
    }

    private static (int denominator, int minMovement) ResolveMinTick(JsonElement product)
    {
        if (!product.TryGetProperty("tickTable", out var table) || table.ValueKind != JsonValueKind.Array)
        {
            return (1, 1);
        }

        foreach (var row in table.EnumerateArray())
        {
            if (row.TryGetProperty("tick", out var tickEl) && tickEl.TryGetDecimal(out var tick))
            {
                var denominator = 1;
                var minMovement = (int)Math.Round(tick, MidpointRounding.AwayFromZero);
                if (tick is 0.05m)
                {
                    denominator = 100;
                    minMovement = 5;
                }
                else if (tick is 0.25m)
                {
                    denominator = 100;
                    minMovement = 25;
                }
                else if (tick < 1m && tick > 0m)
                {
                    denominator = (int)Math.Round(1m / tick, MidpointRounding.AwayFromZero);
                    minMovement = 1;
                }

                return (denominator, minMovement);
            }
        }

        return (1, 1);
    }
}