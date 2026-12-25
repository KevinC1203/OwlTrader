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

    public BrokerSymbolCatalogService(
        IBrokerSymbolSpecProvider? broker,
        SymbolSettingsStore? symbolSettings = null,
        ChartInstrumentRegistry? registry = null,
        MarketDataCatalogApplicationService? marketData = null)
    {
        _broker = broker;
        _symbolSettings = symbolSettings;
        _registry = registry;
        _marketData = marketData;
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
        var merged = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (var local in SearchLocal(query))
        {
            merged[local.Symbol] = local.Payload;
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

                merged[hit.Symbol] = ToSearchPayload(hit);
            }
        }

        return new
        {
            supported = status.supported,
            connected = status.connected,
            source = status.source,
            matches = merged.Values.ToList(),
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

        var (brokerSymbol, resolvedHint) = ResolveLookupSymbol(symbol);
        var result = await _broker.GetSpecAsync(brokerSymbol, exchange, cancellationToken).ConfigureAwait(false);
        var effectiveResolved = result.ResolvedSymbol ?? resolvedHint;
        return new
        {
            supported = result.Supported,
            found = result.Found,
            source = result.Source,
            requestedSymbol = result.RequestedSymbol,
            resolvedSymbol = effectiveResolved,
            spec = result.Spec is null ? null : ToSpecDto(result.Spec),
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

    private IEnumerable<(string Symbol, object Payload)> SearchLocal(string query)
    {
        if (_registry is not null)
        {
            foreach (var entry in _registry.Search(query))
            {
                yield return (entry.Symbol, ToSearchPayload(entry, "registry"));
            }
        }

        if (_marketData is not null)
        {
            foreach (var row in _marketData.LocalCatalog.List())
            {
                if (!string.IsNullOrWhiteSpace(query)
                    && !row.InstrumentId.Contains(query, StringComparison.OrdinalIgnoreCase)
                    && !row.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                yield return (row.InstrumentId, new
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
                && !sym.Symbol.Contains(query, StringComparison.OrdinalIgnoreCase)
                && (sym.DisplayName?.Contains(query, StringComparison.OrdinalIgnoreCase) != true))
            {
                continue;
            }

            yield return (sym.Symbol, ToSearchPayload(sym));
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