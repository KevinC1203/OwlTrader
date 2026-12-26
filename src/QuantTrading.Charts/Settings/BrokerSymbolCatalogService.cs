namespace QuantTrading.Charts.Settings;

using QuantTrading.Abstractions;
using QuantTrading.Application;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class BrokerSymbolCatalogService
{
    private readonly IBrokerSymbolSpecProvider? _broker;
    private readonly SymbolSettingsStore? _symbolSettings;
    private readonly ChartInstrumentRegistry? _registry;
    private readonly MarketDataCatalogApplicationService? _marketData;
    private readonly TaifexMarketDataSpecLookup? _taifexLookup;

    public BrokerSymbolCatalogService(
        IBrokerSymbolSpecProvider? broker,
        SymbolSettingsStore? symbolSettings = null,
        ChartInstrumentRegistry? registry = null,
        MarketDataCatalogApplicationService? marketData = null,
        TaifexMarketDataSpecLookup? taifexLookup = null)
    {
        _broker = broker;
        _symbolSettings = symbolSettings;
        _registry = registry;
        _marketData = marketData;
        _taifexLookup = taifexLookup;
    }

    public async Task<object> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        if (_broker is null)
        {
            return new { supported = false, connected = false, source = (string?)null };
        }

        var status = await _broker.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        return new
        {
            supported = status.Supported,
            connected = status.Connected,
            source = status.Source,
        };
    }

    public Task<object> SearchAsync(string query, CancellationToken cancellationToken = default) =>
        SearchAsync(query, SymbolSearchSourceMode.All, cancellationToken);

    public async Task<object> SearchAsync(
        string query,
        SymbolSearchSourceMode sourceMode,
        CancellationToken cancellationToken = default)
    {
        var status = await GetBrokerEnvelopeAsync(cancellationToken).ConfigureAwait(false);
        var q = query.Trim();
        string? brokerHint = null;

        List<(string Symbol, string? DisplayName, object Payload)> candidates;
        if (sourceMode == SymbolSearchSourceMode.Broker)
        {
            if (!status.connected)
            {
                brokerHint = "尚未連線富邦 API";
                candidates = [];
            }
            else
            {
                candidates = (await SearchBrokerOnlyAsync(q, status, cancellationToken).ConfigureAwait(false)).ToList();
            }
        }
        else if (sourceMode == SymbolSearchSourceMode.Local)
        {
            candidates = SearchLocalDiskOnly(q).ToList();
        }
        else
        {
            candidates = (await MergeAllSourcesAsync(q, status, cancellationToken).ConfigureAwait(false)).ToList();
        }

        var orderedMatches = candidates
            .OrderByDescending(row => SymbolSearchMatcher.ComputeMatchScore(q, row.Symbol, row.DisplayName))
            .ThenBy(row => row.Symbol, StringComparer.OrdinalIgnoreCase)
            .Select(row => row.Payload)
            .ToList();

        return new
        {
            supported = status.supported,
            connected = status.connected,
            source = status.source,
            searchSource = sourceMode.ToString().ToLowerInvariant(),
            brokerDisconnectedHint = brokerHint,
            matches = orderedMatches,
        };
    }

    public async Task<object> GetBrokerSpecAsync(
        string symbol,
        string? exchange,
        CancellationToken cancellationToken = default)
    {
        if (_broker is null)
        {
            return new
            {
                supported = false,
                found = false,
                source = (string?)null,
                resolvedSymbol = (string?)null,
                spec = (object?)null,
            };
        }

        var requestedSymbol = symbol.Trim();
        var stored = _symbolSettings?.TryGet(requestedSymbol);
        var (brokerSymbol, resolvedHint) = ResolveLookupSymbol(requestedSymbol);
        var result = await _broker.GetSpecAsync(brokerSymbol, exchange, cancellationToken).ConfigureAwait(false);
        var effectiveResolved = result.ResolvedSymbol ?? resolvedHint;
        var spec = result.Spec;
        if (spec is not null)
        {
            var omitDisplayName = stored?.IsContinuous == true;
            if (_taifexLookup is not null)
            {
                var prefix = TaifexMarketDataSpecLookup.ExtractFubonProductPrefix(
                    effectiveResolved ?? brokerSymbol);
                var taifex = _taifexLookup.TryGetForFubonProductPrefix(prefix);
                spec = BrokerSymbolSpecTaifexSupplement.Apply(spec, taifex, omitDisplayName);
            }
            else if (omitDisplayName)
            {
                spec = BrokerSymbolSpecTaifexSupplement.WithoutDisplayName(spec);
            }
        }

        return new
        {
            supported = result.Supported,
            found = result.Found,
            source = result.Source,
            requestedSymbol = result.RequestedSymbol,
            resolvedSymbol = effectiveResolved,
            omitDisplayName = stored?.IsContinuous == true,
            spec = spec is null ? null : ToSpecDto(spec),
        };
    }

    private async Task<IEnumerable<(string Symbol, string? DisplayName, object Payload)>> SearchBrokerOnlyAsync(
        string query,
        (bool supported, bool connected, string? source) status,
        CancellationToken cancellationToken)
    {
        if (_broker is null || !status.connected)
        {
            return [];
        }

        var mapper = _symbolSettings?.CreateCanonicalMapper();
        var brokerHits = await _broker.SearchAsync(query, cancellationToken).ConfigureAwait(false);
        return brokerHits.Select(hit =>
        {
            if (mapper?.TryResolveCanonical("fubon", hit.Symbol, out var canonical) == true
                || mapper?.TryResolveCanonical("broker", hit.Symbol, out canonical) == true)
            {
                var def = _symbolSettings?.TryGet(canonical);
                return (canonical, def?.DisplayName ?? hit.DisplayName, ToCanonicalSearchPayload(canonical, def, hit));
            }

            return (hit.Symbol, hit.DisplayName, ToSearchPayload(hit));
        });
    }

    private async Task<IEnumerable<(string Symbol, string? DisplayName, object Payload)>> MergeAllSourcesAsync(
        string query,
        (bool supported, bool connected, string? source) status,
        CancellationToken cancellationToken)
    {
        var merged = new Dictionary<string, (object Payload, string? DisplayName)>(StringComparer.OrdinalIgnoreCase);
        foreach (var local in SearchLocalDiskOnly(query))
        {
            merged[local.Symbol] = (local.Payload, local.DisplayName);
        }

        foreach (var settings in SearchSymbolSettingsOnly(query))
        {
            if (!merged.ContainsKey(settings.Symbol))
            {
                merged[settings.Symbol] = (settings.Payload, settings.DisplayName);
            }
        }

        foreach (var canonical in SearchCanonicalMappings(query))
        {
            if (!merged.ContainsKey(canonical.Symbol))
            {
                merged[canonical.Symbol] = (canonical.Payload, canonical.DisplayName);
            }
        }

        if (_registry is not null)
        {
            foreach (var entry in _registry.Search(query))
            {
                if (merged.ContainsKey(entry.Symbol))
                {
                    continue;
                }

                merged[entry.Symbol] = (ToSearchPayload(entry, "built-in", "內建"), entry.Name);
            }
        }

        if (_broker is not null && status.connected)
        {
            var mapper = _symbolSettings?.CreateCanonicalMapper();
            var brokerHits = await _broker.SearchAsync(query, cancellationToken).ConfigureAwait(false);
            foreach (var hit in brokerHits)
            {
                var symbolKey = hit.Symbol;
                if (mapper?.TryResolveCanonical("fubon", hit.Symbol, out var canonical) == true)
                {
                    symbolKey = canonical;
                }

                if (merged.ContainsKey(symbolKey))
                {
                    continue;
                }

                var def = _symbolSettings?.TryGet(symbolKey);
                merged[symbolKey] = string.Equals(symbolKey, hit.Symbol, StringComparison.OrdinalIgnoreCase)
                    ? (ToSearchPayload(hit), hit.DisplayName)
                    : (ToCanonicalSearchPayload(symbolKey, def, hit), def?.DisplayName ?? hit.DisplayName);
            }
        }

        return merged.Select(kv => (kv.Key, kv.Value.DisplayName, kv.Value.Payload));
    }

    private IEnumerable<(string Symbol, string? DisplayName, object Payload)> SearchLocalDiskOnly(string query)
    {
        foreach (var settings in SearchSymbolSettingsOnly(query))
        {
            yield return settings;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_marketData is not null)
        {
            foreach (var row in _marketData.LocalCatalog.List())
            {
                if (!MatchesQuery(query, row.InstrumentId, row.Name, row.Product))
                {
                    continue;
                }

                seen.Add(row.InstrumentId);
                yield return (row.InstrumentId, row.Name, LocalDiskPayload(row.InstrumentId, row.Name, row));
            }

            foreach (var discovered in CatalogSymbolDiscovery.Search(
                         _marketData.CatalogRootDirectory,
                         query,
                         id => _marketData.LocalCatalog.TryGet(id)?.Name
                             ?? ResolveDisplayNameFromInstrumentId(id),
                         id => _marketData.LocalCatalog.TryGet(id)?.Product))
            {
                var storageKey = string.IsNullOrWhiteSpace(discovered.StorageSourceId)
                    ? discovered.InstrumentId
                    : $"{discovered.StorageSourceId}/{discovered.InstrumentId}";
                if (!seen.Add(storageKey))
                {
                    continue;
                }

                var name = discovered.DisplayName
                    ?? _marketData.LocalCatalog.TryGet(discovered.InstrumentId)?.Name
                    ?? ResolveDisplayNameFromInstrumentId(discovered.InstrumentId);
                var sourceId = string.IsNullOrWhiteSpace(discovered.StorageSourceId) ? "local" : discovered.StorageSourceId;
                yield return (discovered.InstrumentId, name, new
                {
                    symbol = discovered.InstrumentId,
                    exchange = "TAIFEX",
                    name,
                    assetClass = "futures",
                    source = sourceId,
                    sourceLabel = FormatCatalogStorageSourceLabel(discovered.StorageSourceId),
                    storageSourceId = discovered.StorageSourceId,
                });
            }
        }
    }

    private IEnumerable<(string Symbol, string? DisplayName, object Payload)> SearchCanonicalMappings(string query)
    {
        if (_symbolSettings is null || string.IsNullOrWhiteSpace(query))
        {
            yield break;
        }

        var mapper = _symbolSettings.CreateCanonicalMapper();
        foreach (var canonical in mapper.FindCanonicalSymbolsMatchingQuery(query))
        {
            if (_symbolSettings.TryGet(canonical) is not { } def)
            {
                continue;
            }

            yield return (canonical, def.DisplayName, ToSearchPayload(def));
        }
    }

    private IEnumerable<(string Symbol, string? DisplayName, object Payload)> SearchSymbolSettingsOnly(string query)
    {
        if (_symbolSettings is null)
        {
            yield break;
        }

        var mapper = _symbolSettings.CreateCanonicalMapper();
        foreach (var sym in _symbolSettings.List())
        {
            var mapping = mapper.GetEffectiveMapping(sym.Symbol);
            var externalCodes = mapping.ExternalCodes.Select(e => e.Code).ToList();
            if (!MatchesQuery(query, sym.Symbol, sym.DisplayName)
                && !externalCodes.Any(code => MatchesQuery(query, code, sym.DisplayName)))
            {
                continue;
            }

            yield return (sym.Symbol, sym.DisplayName, ToSearchPayload(sym));
        }
    }

    private static bool MatchesQuery(string query, string symbol, string? displayName, string? productCode = null) =>
        string.IsNullOrWhiteSpace(query)
        || SymbolSearchMatcher.Matches(query, symbol, displayName, productCode);

    private static object LocalDiskPayload(string instrumentId, string? name, LocalCatalogInstrument row) =>
        new
        {
            symbol = instrumentId,
            exchange = row.Exchange
                ?? (string.Equals(row.AssetClass, "Stock", StringComparison.OrdinalIgnoreCase) ? "TWSE" : "TAIFEX"),
            name = name ?? instrumentId,
            assetClass = row.AssetClass.ToLowerInvariant(),
            source = "local",
            sourceLabel = "本機",
        };

    private string? ResolveDisplayNameFromInstrumentId(string instrumentId)
    {
        var prefix = TaifexMarketDataSpecLookup.ExtractFubonProductPrefix(instrumentId);
        return _taifexLookup?.TryGetForFubonProductPrefix(prefix)?.Name;
    }

    private async Task<(bool supported, bool connected, string? source)> GetBrokerEnvelopeAsync(
        CancellationToken cancellationToken)
    {
        if (_broker is null)
        {
            return (false, false, null);
        }

        var status = await _broker.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        return (status.Supported, status.Connected, status.Source);
    }

    private object ToSearchPayload(ChartSymbolEntry entry, string source, string? sourceLabel = null) =>
        new
        {
            symbol = entry.Symbol,
            exchange = entry.Exchange,
            name = entry.Name,
            assetClass = entry.AssetClass,
            source,
            sourceLabel = sourceLabel ?? source,
        };

    private static object ToSearchPayload(BrokerSymbolSearchHit hit) =>
        new
        {
            symbol = hit.Symbol,
            exchange = hit.Exchange,
            name = hit.DisplayName,
            assetClass = hit.AssetClass.ToLowerInvariant(),
            resolvedSymbol = hit.ResolvedSymbol,
            source = "broker",
            sourceLabel = "富邦 API",
        };

    private object ToSearchPayload(SymbolDefinition sym)
    {
        object? active = null;
        string? rolloverHint = null;
        if (sym.IsContinuous)
        {
            try
            {
                var resolution = _symbolSettings!.CreateContinuousResolver()
                    .ResolveActiveContract(sym, DateTimeOffset.UtcNow);
                active = resolution.BrokerMarketDataSymbol ?? resolution.OutrightInstrumentId;
                rolloverHint = $"{resolution.RolloverTradingDay:yyyy-MM-dd} {resolution.RolloverTime:HH:mm}";
            }
            catch (InvalidOperationException)
            {
            }
        }

        var isBuiltIn = sym.IsBuiltIn;
        var mapper = _symbolSettings?.CreateCanonicalMapper();
        var mapping = mapper?.GetEffectiveMapping(sym.Symbol);
        var mappedSources = BuildMappedSourceBadges(mapping);
        return new
        {
            symbol = sym.Symbol,
            exchange = sym.Exchange,
            name = sym.DisplayName,
            assetClass = sym.AssetClass.ToString().ToLowerInvariant(),
            isContinuous = sym.IsContinuous,
            activeContract = active,
            rolloverHint,
            source = isBuiltIn ? "built-in" : "custom",
            sourceLabel = isBuiltIn ? "內建" : "自訂",
            mappedSources,
        };
    }

    private static object ToCanonicalSearchPayload(
        string canonical,
        SymbolDefinition? def,
        BrokerSymbolSearchHit brokerHit)
    {
        var mappedSources = new[] { "富邦 API", "來源映射" };
        return new
        {
            symbol = canonical,
            exchange = def?.Exchange ?? brokerHit.Exchange,
            name = def?.DisplayName ?? brokerHit.DisplayName,
            assetClass = def?.AssetClass.ToString().ToLowerInvariant() ?? brokerHit.AssetClass.ToLowerInvariant(),
            resolvedSymbol = brokerHit.ResolvedSymbol,
            source = "custom",
            sourceLabel = "來源映射",
            mappedSources,
            brokerSymbol = brokerHit.Symbol,
        };
    }

    private static IReadOnlyList<string> BuildMappedSourceBadges(SymbolSourceMapping? mapping)
    {
        if (mapping is null || mapping.ExternalCodes.Count == 0)
        {
            return [];
        }

        return mapping.ExternalCodes
            .Select(e => e.SourceId switch
            {
                "taifex" => "TAIFEX",
                "fubon" => "富邦",
                _ => e.SourceId,
            })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static object ToSpecDto(BrokerSymbolSpecPatch patch) =>
        new
        {
            displayName = patch.DisplayName,
            description = patch.Description,
            assetClass = patch.AssetClass,
            exchange = patch.Exchange,
            priceScaleDenominator = patch.PriceScaleDenominator,
            minMovement = patch.MinMovement,
            bigPointValue = patch.BigPointValue,
            currency = patch.Currency,
            settlementOrExpiry = patch.SettlementOrExpiry,
        };

    private (string BrokerSymbol, string? ResolvedHint) ResolveLookupSymbol(string symbol)
    {
        var mapper = _symbolSettings?.CreateCanonicalMapper();
        if (mapper?.TryResolveExternal(symbol, "fubon", out var fubonCode) == true
            && _symbolSettings?.TryGet(symbol) is not { IsContinuous: true })
        {
            return (fubonCode, fubonCode);
        }

        if (_symbolSettings?.TryGet(symbol) is { IsContinuous: true } continuous)
        {
            try
            {
                var active = _symbolSettings.CreateContinuousResolver()
                    .ResolveActiveContract(continuous, DateTimeOffset.UtcNow);
                var broker = active.BrokerMarketDataSymbol ?? active.OutrightInstrumentId;
                return (broker, broker);
            }
            catch (InvalidOperationException)
            {
            }
        }

        return (symbol.Trim(), null);
    }

    private static string FormatCatalogStorageSourceLabel(string? storageSourceId) =>
        CatalogDataSourceIds.Normalize(storageSourceId) switch
        {
            CatalogDataSourceIds.Fubon => "富邦 API",
            CatalogDataSourceIds.Taifex => "期交所",
            CatalogDataSourceIds.Custom => "自訂",
            _ => "本機",
        };
}