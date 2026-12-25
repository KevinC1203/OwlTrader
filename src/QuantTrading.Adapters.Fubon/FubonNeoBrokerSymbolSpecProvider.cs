namespace QuantTrading.Adapters.Fubon;

using QuantTrading.Abstractions;

public sealed class FubonNeoBrokerSymbolSpecProvider : IBrokerSymbolSpecProvider
{
    private const string Source = "FubonNeo";
    private static readonly TimeSpan CatalogTtl = TimeSpan.FromMinutes(30);

    private readonly IFubonQuoteGateway _gateway;
    private readonly object _cacheGate = new();
    private IReadOnlyList<FubonDirectoryEntry>? _futDirectory;
    private IReadOnlyList<FubonDirectoryEntry>? _stockDirectory;
    private IReadOnlyList<FubonProductSpecEntry>? _futureProducts;
    private IReadOnlyList<FubonProductSpecEntry>? _optionProducts;
    private DateTimeOffset _catalogExpires = DateTimeOffset.MinValue;

    public FubonNeoBrokerSymbolSpecProvider(IFubonQuoteGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public ValueTask<BrokerSymbolCatalogStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        return ValueTask.FromResult(new BrokerSymbolCatalogStatus(
            Supported: true,
            Connected: _gateway.IsConnected,
            Source));
    }

    public async ValueTask<IReadOnlyList<BrokerSymbolSearchHit>> SearchAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        if (!_gateway.IsConnected)
        {
            return [];
        }

        await EnsureCatalogAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var q = query.Trim();
        var hits = new List<BrokerSymbolSearchHit>();
        foreach (var entry in EnumerateCatalogEntries())
        {
            if (!MatchesQuery(entry.Symbol, entry.DisplayName, entry.ProductCode, q))
            {
                continue;
            }

            hits.Add(entry.Hit);
        }

        return hits;
    }

    public async ValueTask<BrokerSymbolSpecResult> GetSpecAsync(
        string symbol,
        string? exchange,
        CancellationToken cancellationToken = default)
    {
        _ = exchange;
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return NotFound(symbol, resolved: null);
        }

        if (!_gateway.IsConnected)
        {
            return new BrokerSymbolSpecResult(
                Supported: true,
                Found: false,
                Source,
                symbol.Trim(),
                null,
                null);
        }

        await EnsureCatalogAsync(cancellationToken).ConfigureAwait(false);
        var requested = symbol.Trim();
        FubonSymbolTickerSnapshot? ticker;
        try
        {
            ticker = await _gateway.TryGetTickerSnapshotAsync(requested, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            return NotFound(requested, resolved: null);
        }

        if (ticker is null)
        {
            return NotFound(requested, resolved: null);
        }

        var product = ResolveProduct(ticker.Product);
        var patch = FubonSymbolSpecMapper.ToSpecPatch(ticker, product);
        return new BrokerSymbolSpecResult(
            Supported: true,
            Found: true,
            Source,
            requested,
            ticker.ResolvedSymbol ?? requested,
            patch);
    }

    private BrokerSymbolSpecResult NotFound(string symbol, string? resolved) =>
        new(Supported: true, Found: false, Source, symbol.Trim(), resolved, null);

    private async Task EnsureCatalogAsync(CancellationToken cancellationToken)
    {
        lock (_cacheGate)
        {
            if (_catalogExpires > DateTimeOffset.UtcNow && _futDirectory is not null)
            {
                return;
            }
        }

        var futures = await _gateway.ListDirectoryAsync(FubonQuoteAssetClass.Future, cancellationToken).ConfigureAwait(false);
        var stocks = await _gateway.ListDirectoryAsync(FubonQuoteAssetClass.Stock, cancellationToken).ConfigureAwait(false);
        var futureProducts = await _gateway.ListFutOptProductsAsync(FubonQuoteAssetClass.Future, cancellationToken).ConfigureAwait(false);
        var optionProducts = await _gateway.ListFutOptProductsAsync(FubonQuoteAssetClass.Option, cancellationToken).ConfigureAwait(false);

        lock (_cacheGate)
        {
            _futDirectory = futures;
            _stockDirectory = stocks;
            _futureProducts = futureProducts;
            _optionProducts = optionProducts;
            _catalogExpires = DateTimeOffset.UtcNow.Add(CatalogTtl);
        }
    }

    private FubonProductSpecEntry? ResolveProduct(string? productCode)
    {
        if (string.IsNullOrWhiteSpace(productCode))
        {
            return null;
        }

        lock (_cacheGate)
        {
            return _futureProducts?.FirstOrDefault(p => string.Equals(p.Product, productCode, StringComparison.OrdinalIgnoreCase))
                ?? _optionProducts?.FirstOrDefault(p => string.Equals(p.Product, productCode, StringComparison.OrdinalIgnoreCase));
        }
    }

    private IEnumerable<(string Symbol, string? DisplayName, string? ProductCode, BrokerSymbolSearchHit Hit)> EnumerateCatalogEntries()
    {
        lock (_cacheGate)
        {
            if (_futureProducts is not null)
            {
                foreach (var product in _futureProducts)
                {
                    yield return (product.Product, product.Name, product.Product, FubonSymbolSpecMapper.ToSearchHit(product));
                }
            }

            if (_futDirectory is not null)
            {
                foreach (var row in _futDirectory)
                {
                    yield return (row.InstrumentId, row.Name, row.Product, FubonSymbolSpecMapper.ToSearchHit(row));
                }
            }

            if (_stockDirectory is not null)
            {
                foreach (var row in _stockDirectory)
                {
                    yield return (row.InstrumentId, row.Name, row.Product, FubonSymbolSpecMapper.ToSearchHit(row));
                }
            }
        }
    }

    private static bool MatchesQuery(string symbol, string? name, string? product, string query)
    {
        if (ContainsNormalized(symbol, query))
        {
            return true;
        }

        if (name is not null && ContainsNormalized(name, query))
        {
            return true;
        }

        return product is not null && ContainsNormalized(product, query);
    }

    private static bool ContainsNormalized(string haystack, string needle)
    {
        if (haystack.Contains(needle, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var h = haystack.Replace("台", "臺");
        var n = needle.Replace("台", "臺");
        return h.Contains(n, StringComparison.OrdinalIgnoreCase);
    }
}