namespace QuantTrading.Charts.Settings;

using System.Text.Json;
using QuantTrading.Abstractions;
using QuantTrading.Domain;
using QuantTrading.Strategy.Execution;
using QuantTrading.TradingCalendar;

public sealed class SymbolSettingsStore
{
    private readonly string _instrumentsPath;
    private readonly string _customPath;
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
        string? customSymbolsPath = null)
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
        Reload();
    }

    public string CustomSymbolsPath => _customPath;

    public SymbolContinuousContractResolver CreateContinuousResolver() =>
        new(_holidays, _taifexRollover, LoadMarketDataPrefixes());

    /// <summary>Maps a non-continuous canonical/product root to the active internal outright contract.</summary>
    public string? TryResolveFrontMonthOutright(string logicalSymbol, DateTimeOffset asOfUtc, string adapterId = "fubon")
    {
        if (_taifexRollover is null || string.IsNullOrWhiteSpace(logicalSymbol))
        {
            return null;
        }

        var symbol = logicalSymbol.Trim();
        var mapper = CreateCanonicalMapper();
        var execMapped = mapper.TryResolveExecutionSymbol(symbol, adapterId);
        var product = ContinuousContractResolver.MapToProductCode(execMapped ?? symbol);
        var def = TryGet(symbol) ?? TryGet(product);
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
            _sourceMappings[key] = mapping;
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

        Validate(symbol);
        lock (_gate)
        {
            _bySymbol[symbol.Symbol] = symbol with { IsBuiltIn = false };
            PersistCustom();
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
            return stored;
        }

        return TaiwanFuturesSourceMappingDefaults.ResolveForSymbol(key, _bySymbol.GetValueOrDefault(key));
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