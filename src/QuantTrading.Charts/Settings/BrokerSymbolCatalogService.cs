namespace QuantTrading.Charts.Settings;

using QuantTrading.Abstractions;
using QuantTrading.Application;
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

    public async Task<object> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        var status = await GetBrokerEnvelopeAsync(cancellationToken).ConfigureAwait(false);
        var merged = new Dictionary<string, (object Payload, string? DisplayName)>(StringComparer.OrdinalIgnoreCase);
        foreach (var local in SearchLocal(query))
        {
            merged[local.Symbol] = (local.Payload, local.DisplayName);
        }

        if (_broker is not null && status.connected)
        {
            var brokerHits = await _broker.SearchAsync(query, cancellationToken).ConfigureAwait(false);
            foreach (var hit in brokerHits)
            {
                if (merged.ContainsKey(hit.Symbol))
                {
                    continue;
                }

                merged[hit.Symbol] = (ToSearchPayload(hit), hit.DisplayName);
            }
        }

        var q = query.Trim();
        var orderedMatches = merged
            .Select(kv => (Symbol: kv.Key, kv.Value.DisplayName, kv.Value.Payload))
            .OrderByDescending(row => SymbolSearchMatcher.ComputeMatchScore(q, row.Symbol, row.DisplayName))
            .ThenBy(row => row.Symbol, StringComparer.OrdinalIgnoreCase)
            .Select(row => row.Payload)
            .ToList();

        return new
        {
            supported = status.supported,
            connected = status.connected,
            source = status.source,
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

    private IEnumerable<(string Symbol, string? DisplayName, object Payload)> SearchLocal(string query)
    {
        if (_registry is not null)
        {
            foreach (var entry in _registry.Search(query))
            {
                yield return (entry.Symbol, entry.Name, ToSearchPayload(entry, "registry"));
            }
        }

        if (_marketData is not null)
        {
            foreach (var row in _marketData.LocalCatalog.List())
            {
                if (!string.IsNullOrWhiteSpace(query)
                    && !SymbolSearchMatcher.Matches(query, row.InstrumentId, row.Name))
                {
                    continue;
                }

                yield return (row.InstrumentId, row.Name, new
                {
                    symbol = row.InstrumentId,
                    exchange = row.Exchange
                        ?? (string.Equals(row.AssetClass, "Stock", StringComparison.OrdinalIgnoreCase) ? "TWSE" : "TAIFEX"),
                    name = row.Name,
                    assetClass = row.AssetClass.ToLowerInvariant(),
                    source = "local-catalog",
                });
            }
        }

        if (_symbolSettings is null)
        {
            yield break;
        }

        foreach (var sym in _symbolSettings.List())
        {
            if (!string.IsNullOrWhiteSpace(query)
                && !SymbolSearchMatcher.Matches(query, sym.Symbol, sym.DisplayName))
            {
                continue;
            }

            yield return (sym.Symbol, sym.DisplayName, ToSearchPayload(sym));
        }
    }

    private object ToSearchPayload(ChartSymbolEntry entry, string source) =>
        new
        {
            symbol = entry.Symbol,
            exchange = entry.Exchange,
            name = entry.Name,
            assetClass = entry.AssetClass,
            source,
        };

    private static object ToSearchPayload(BrokerSymbolSearchHit hit) =>
        new
        {
            symbol = hit.Symbol,
            exchange = hit.Exchange,
            name = hit.DisplayName,
            assetClass = hit.AssetClass.ToLowerInvariant(),
            resolvedSymbol = hit.ResolvedSymbol,
            source = hit.Source,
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

        return new
        {
            symbol = sym.Symbol,
            exchange = sym.Exchange,
            name = sym.DisplayName,
            assetClass = sym.AssetClass.ToString().ToLowerInvariant(),
            isContinuous = sym.IsContinuous,
            activeContract = active,
            rolloverHint,
            source = sym.IsBuiltIn ? "built-in" : "symbol-settings",
        };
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
}