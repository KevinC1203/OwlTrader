namespace QuantTrading.TradingCalendar;

using System.Text.Json;
using QuantTrading.Abstractions;
using QuantTrading.Domain;

/// <summary>Loads REQ-000 rules from instruments.taifex.json.</summary>
public sealed class TaifexInstrumentSpecificationSource : IInstrumentSpecificationSource
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly Dictionary<string, ProductRules> _products;

    private TaifexInstrumentSpecificationSource(Dictionary<string, ProductRules> products) =>
        _products = products;

    public static TaifexInstrumentSpecificationSource LoadFromFile(string instrumentsPath)
    {
        if (!File.Exists(instrumentsPath))
        {
            throw new InvalidOperationException($"Instrument config not found: {instrumentsPath}");
        }

        using var stream = File.OpenRead(instrumentsPath);
        var doc = JsonSerializer.Deserialize<InstrumentsFile>(stream, JsonOptions)
            ?? throw new InvalidOperationException("Invalid instruments file.");

        if (doc.Products is null)
        {
            throw new InvalidOperationException("Missing products array.");
        }

        var map = new Dictionary<string, ProductRules>(StringComparer.Ordinal);
        foreach (var product in doc.Products)
        {
            if (string.IsNullOrWhiteSpace(product.ProductCode))
            {
                throw new InvalidOperationException("Product with empty productCode.");
            }

            if (product.Multiplier is null or <= 0)
            {
                throw new InvalidOperationException($"{product.ProductCode}: multiplier is required.");
            }

            if (product.TickTable is null || product.TickTable.Count == 0)
            {
                throw new InvalidOperationException($"{product.ProductCode}: tickTable is required.");
            }

            map[product.ProductCode] = ProductRules.From(product);
        }

        return new TaifexInstrumentSpecificationSource(map);
    }

    public InstrumentSpecificationValidation ValidateOrder(
        OrderRequest request,
        TradingSessionKind sessionKind,
        bool requireVerifiedProducts)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryResolveProductCode(request.InstrumentId, out var productCode))
        {
            return InstrumentSpecificationValidation.Reject("REQ000_UNKNOWN_INSTRUMENT", "Instrument is not listed in TAIFEX config.");
        }

        if (!_products.TryGetValue(productCode, out var rules))
        {
            return InstrumentSpecificationValidation.Reject("REQ000_UNKNOWN_INSTRUMENT", $"Product {productCode} is not configured.");
        }

        if (requireVerifiedProducts && !rules.Verified)
        {
            return InstrumentSpecificationValidation.Reject("REQ000_UNVERIFIED", $"{productCode}: verified must be true.");
        }

        if (requireVerifiedProducts && string.IsNullOrWhiteSpace(rules.BrokerOrderSymbol))
        {
            return InstrumentSpecificationValidation.Reject(
                "REQ000_MISSING_ORDER_SYMBOL",
                $"{productCode}: brokerSymbols.order is required to submit live orders.");
        }

        var isNight = sessionKind == TradingSessionKind.Night;
        if (isNight && !rules.SupportsNightSession)
        {
            return InstrumentSpecificationValidation.Reject("REQ000_NO_NIGHT_SESSION", $"{productCode} does not support night session orders.");
        }

        var maxQty = rules.ResolveMaxQuantity(request.OrderType, isNight);
        if (request.Quantity.Value > maxQty)
        {
            return InstrumentSpecificationValidation.Reject(
                "REQ000_MAX_QTY",
                $"Quantity {request.Quantity.Value} exceeds max {maxQty} for {productCode}.");
        }

        if (request.OrderType == OrderType.Limit && request.LimitPrice is not null)
        {
            if (!rules.TryGetTick(request.LimitPrice.Value.Value, out var tick))
            {
                return InstrumentSpecificationValidation.Reject("REQ000_TICK", "Unable to resolve tick size for price.");
            }

            var price = request.LimitPrice.Value.Value;
            if (tick > 0 && price % tick != 0)
            {
                return InstrumentSpecificationValidation.Reject(
                    "REQ000_TICK",
                    $"Limit price {price} is not aligned to tick {tick}.");
            }
        }

        return InstrumentSpecificationValidation.Accept();
    }

    public string? TryGetBrokerOrderSymbol(InstrumentId instrumentId)
    {
        if (!TryResolveProductCode(instrumentId, out var productCode)
            || !_products.TryGetValue(productCode, out var rules))
        {
            return null;
        }

        return rules.BrokerOrderSymbol;
    }

    public string? TryGetBrokerMarketDataSymbol(InstrumentId instrumentId)
    {
        if (CalendarSpreadSymbol.TryParse(instrumentId, out var spread, out _))
        {
            var spreadRules = ResolveProductRulesForRoot(spread!.ProductRoot);
            var spreadPrefix = spreadRules?.BrokerMarketDataSymbol ?? spreadRules?.BrokerOrderSymbol;
            if (!string.IsNullOrWhiteSpace(spreadPrefix))
            {
                return TaifexBrokerContractCodec.FormatCalendarSpreadMarketDataSymbol(
                    spreadPrefix,
                    spread.NearExpiryYyyyMm,
                    spread.FarExpiryYyyyMm);
            }

            return null;
        }

        if (!TryResolveProductCode(instrumentId, out var productCode)
            || !_products.TryGetValue(productCode, out var rules))
        {
            return null;
        }

        var value = instrumentId.Value;
        var dash = value.IndexOf('-', StringComparison.Ordinal);
        if (dash > 0 && dash < value.Length - 1)
        {
            var expiryYyyyMm = value[(dash + 1)..];
            if (expiryYyyyMm.Length == 6 && expiryYyyyMm.All(char.IsDigit))
            {
                var prefix = rules.BrokerMarketDataSymbol ?? rules.BrokerOrderSymbol;
                if (!string.IsNullOrWhiteSpace(prefix))
                {
                    return TaifexBrokerContractCodec.FormatMarketDataSymbol(prefix, expiryYyyyMm);
                }
            }
        }

        return rules.BrokerMarketDataSymbol ?? rules.BrokerOrderSymbol;
    }

    private ProductRules? ResolveProductRulesForRoot(string productRoot)
    {
        if (string.IsNullOrWhiteSpace(productRoot))
        {
            return null;
        }

        var normalized = productRoot.Trim().ToUpperInvariant();
        if (_products.TryGetValue(normalized, out var direct))
        {
            return direct;
        }

        var canonical = TryResolveCanonicalProductFromBrokerPrefix(normalized);
        if (!string.IsNullOrWhiteSpace(canonical) && _products.TryGetValue(canonical, out var mapped))
        {
            return mapped;
        }

        return null;
    }

    public bool TryGetSupportsNightSession(string productCode, out bool supportsNight)
    {
        if (_products.TryGetValue(productCode, out var rules))
        {
            supportsNight = rules.SupportsNightSession;
            return true;
        }

        supportsNight = false;
        return false;
    }

    public InstrumentId? TryMapBrokerReportSymbol(string brokerSymbol, string expiryYyyyMm)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brokerSymbol);
        var normalizedExpiry = expiryYyyyMm.Replace("/", string.Empty, StringComparison.Ordinal).Trim();
        foreach (var (productCode, rules) in _products)
        {
            if (rules.BrokerReportSymbol is { } report
                && string.Equals(report, brokerSymbol, StringComparison.OrdinalIgnoreCase))
            {
                return new InstrumentId($"{productCode}-{normalizedExpiry}");
            }

            if (string.Equals(productCode, brokerSymbol, StringComparison.OrdinalIgnoreCase))
            {
                return new InstrumentId($"{productCode}-{normalizedExpiry}");
            }
        }

        return null;
    }

    /// <summary>Maps broker month-code prefix (e.g. MXF, TXF) to REQ-000 product code (MTX, TX).</summary>
    public string? TryResolveCanonicalProductFromBrokerPrefix(string brokerPrefix)
    {
        if (string.IsNullOrWhiteSpace(brokerPrefix))
        {
            return null;
        }

        var prefix = brokerPrefix.Trim().ToUpperInvariant();
        foreach (var (productCode, rules) in _products)
        {
            if (rules.BrokerMarketDataSymbol is { } marketData
                && string.Equals(marketData, prefix, StringComparison.OrdinalIgnoreCase))
            {
                return productCode;
            }

            if (rules.BrokerReportSymbol is { } report
                && string.Equals(report, prefix, StringComparison.OrdinalIgnoreCase))
            {
                return productCode;
            }

            if (rules.BrokerOrderSymbol is { } order
                && string.Equals(order, prefix, StringComparison.OrdinalIgnoreCase))
            {
                return productCode;
            }
        }

        return TaiwanFuturesExecutableInstrument.MapBrokerPrefixToCanonicalProduct(prefix);
    }

    private static bool TryResolveProductCode(InstrumentId instrumentId, out string productCode)
    {
        var value = instrumentId.Value;
        var dash = value.IndexOf('-', StringComparison.Ordinal);
        productCode = dash > 0 ? value[..dash] : value;
        return !string.IsNullOrWhiteSpace(productCode);
    }

    private sealed class ProductRules
    {
        public required bool Verified { get; init; }

        public required bool SupportsNightSession { get; init; }

        public required IReadOnlyList<TickStep> TickTable { get; init; }

        public required MaxQtyRules MaxQty { get; init; }

        public string? BrokerOrderSymbol { get; init; }

        public string? BrokerMarketDataSymbol { get; init; }

        public string? BrokerReportSymbol { get; init; }

        public static ProductRules From(ProductEntry entry)
        {
            var night = entry.Sessions?.Night;
            var supportsNight = night is { Count: >= 2 };
            var ticks = entry.TickTable!
                .OrderBy(t => t.FromPrice ?? 0)
                .Select(t => new TickStep(t.FromPrice ?? 0, t.Tick ?? 0))
                .ToList();

            return new ProductRules
            {
                Verified = entry.Verified == true,
                SupportsNightSession = supportsNight,
                TickTable = ticks,
                MaxQty = MaxQtyRules.From(entry.MaxOrderQty),
                BrokerOrderSymbol = entry.BrokerSymbols?.Order,
                BrokerMarketDataSymbol = entry.BrokerSymbols?.MarketData,
                BrokerReportSymbol = entry.BrokerSymbols?.Report ?? entry.BrokerSymbols?.Position,
            };
        }

        public decimal ResolveMaxQuantity(OrderType orderType, bool isNight)
        {
            var bucket = orderType switch
            {
                OrderType.Market => MaxQty.Market,
                OrderType.Limit => MaxQty.Limit,
                _ => MaxQty.Limit,
            };
            return isNight ? bucket.Night : bucket.Day;
        }

        public bool TryGetTick(decimal price, out decimal tick)
        {
            tick = 0;
            TickStep? selected = null;
            foreach (var tickStep in TickTable)
            {
                if (price >= tickStep.FromPrice)
                {
                    selected = tickStep;
                }
            }

            if (selected is not { } matched || matched.Tick <= 0)
            {
                return false;
            }

            tick = matched.Tick;
            return true;
        }
    }

    private readonly record struct TickStep(decimal FromPrice, decimal Tick);

    private sealed class MaxQtyRules
    {
        public required QtyBucket Market { get; init; }

        public required QtyBucket Limit { get; init; }

        public static MaxQtyRules From(MaxOrderQtyEntry? entry)
        {
            entry ??= new MaxOrderQtyEntry();
            return new MaxQtyRules
            {
                Market = QtyBucket.From(entry.Market),
                Limit = QtyBucket.From(entry.Limit),
            };
        }
    }

    private readonly record struct QtyBucket(decimal Day, decimal Night)
    {
        public static QtyBucket From(SessionQtyEntry? entry)
        {
            entry ??= new SessionQtyEntry();
            return new QtyBucket(entry.Day ?? decimal.MaxValue, entry.Night ?? decimal.MaxValue);
        }
    }

    private sealed class InstrumentsFile
    {
        public List<ProductEntry>? Products { get; init; }
    }

    private sealed class ProductEntry
    {
        public string? ProductCode { get; init; }

        public bool? Verified { get; init; }

        public decimal? Multiplier { get; init; }

        public List<TickEntry>? TickTable { get; init; }

        public SessionsEntry? Sessions { get; init; }

        public MaxOrderQtyEntry? MaxOrderQty { get; init; }

        public BrokerSymbolsEntry? BrokerSymbols { get; init; }
    }

    private sealed class TickEntry
    {
        public decimal? FromPrice { get; init; }

        public decimal? Tick { get; init; }
    }

    private sealed class SessionsEntry
    {
        public List<string>? Day { get; init; }

        public List<string>? Night { get; init; }
    }

    private sealed class MaxOrderQtyEntry
    {
        public SessionQtyEntry? Market { get; init; }

        public SessionQtyEntry? Limit { get; init; }

        public SessionQtyEntry? MarketWithProtection { get; init; }
    }

    private sealed class SessionQtyEntry
    {
        public decimal? Day { get; init; }

        public decimal? Night { get; init; }
    }

    private sealed class BrokerSymbolsEntry
    {
        public string? Order { get; init; }

        public string? MarketData { get; init; }

        public string? Report { get; init; }

        public string? Position { get; init; }
    }
}