namespace QuantTrading.Charts.Settings;

using QuantTrading.Abstractions;
using QuantTrading.Domain;
using QuantTrading.Strategy.Execution;
using QuantTrading.TradingCalendar;

public static class SymbolSettingsExecutionHelper
{
    public static string? TryResolveBrokerExecutionSymbol(
        ICanonicalSymbolMapper? mapper,
        string logicalSymbol,
        string adapterId = "fubon") =>
        mapper?.TryResolveExecutionSymbol(logicalSymbol, adapterId);

    public static string? TryResolveOutrightInstrumentId(
        SymbolSettingsStore? store,
        string logicalSymbol,
        DateTimeOffset asOfUtc)
    {
        if (store?.TryGet(logicalSymbol) is not { IsContinuous: true } def)
        {
            return null;
        }

        var active = store.CreateContinuousResolver().ResolveActiveContract(def, asOfUtc);
        return active.OutrightInstrumentId;
    }

    /// <summary>
    /// Resolves a canonical or logical symbol to the internal outright instrument used for orders
    /// (e.g. MTX → MTX-202701). Shared by manual/on-chart orders and strategy live routing.
    /// </summary>
    public static string? TryResolveExecutableInstrumentId(
        SymbolSettingsStore? store,
        string logicalSymbol,
        DateTimeOffset asOfUtc,
        string adapterId = "fubon")
    {
        if (string.IsNullOrWhiteSpace(logicalSymbol))
        {
            return null;
        }

        var symbol = logicalSymbol.Trim();
        if (IsExplicitOutrightOrStock(symbol, store))
        {
            return symbol;
        }

        var continuous = TryResolveOutrightInstrumentId(store, symbol, asOfUtc);
        if (continuous is not null)
        {
            return continuous;
        }

        return store?.TryResolveFrontMonthOutright(symbol, asOfUtc, adapterId);
    }

    public static string? TryResolveMarketDataInstrumentId(
        SymbolSettingsStore? store,
        string logicalSymbol,
        DateTimeOffset asOfUtc)
    {
        if (string.IsNullOrWhiteSpace(logicalSymbol))
        {
            return null;
        }

        var symbol = logicalSymbol.Trim();
        var mapper = store?.CreateCanonicalMapper();

        if (store?.TryGet(symbol) is { IsContinuous: true } continuousDef)
        {
            var active = store.CreateContinuousResolver().ResolveActiveContract(continuousDef, asOfUtc);
            var fromSources = TryResolveBrokerMarketDataPrefix(mapper, symbol);
            if (fromSources is not null
                && !IsBrokerMonthContract(fromSources)
                && TryParseOutrightExpiry(active.OutrightInstrumentId, out var expiry))
            {
                return TaifexBrokerContractCodec.FormatMarketDataSymbol(fromSources, expiry);
            }

            return active.BrokerMarketDataSymbol ?? active.OutrightInstrumentId;
        }

        var brokerPrefix = SelectEnabledBrokerDataSourceCode(mapper, symbol)
            ?? TryResolveBrokerExecutionSymbol(mapper, symbol);
        if (string.IsNullOrWhiteSpace(brokerPrefix))
        {
            return null;
        }

        if (IsBrokerMonthContract(brokerPrefix))
        {
            return brokerPrefix;
        }

        var outright = TryResolveExecutableInstrumentId(store, symbol, asOfUtc);
        if (outright is not null && TryParseOutrightExpiry(outright, out var yyyyMm))
        {
            return TaifexBrokerContractCodec.FormatMarketDataSymbol(brokerPrefix, yyyyMm);
        }

        return brokerPrefix;
    }

    public static decimal ResolveBigPointValue(SymbolSettingsStore? store, string symbol, decimal fallback) =>
        store?.TryGet(symbol)?.BigPointValue ?? fallback;

    private static string? SelectEnabledBrokerDataSourceCode(ICanonicalSymbolMapper? mapper, string canonicalSymbol)
    {
        if (mapper is null)
        {
            return null;
        }

        return mapper.GetEffectiveMapping(canonicalSymbol).DataSources
            .Where(d => d.Enabled && d.SourceType == SymbolDataSourceType.BrokerFubon)
            .OrderBy(d => d.Priority)
            .Select(d => d.SymbolCode)
            .FirstOrDefault();
    }

    private static string? TryResolveBrokerMarketDataPrefix(ICanonicalSymbolMapper? mapper, string canonicalSymbol) =>
        SelectEnabledBrokerDataSourceCode(mapper, canonicalSymbol)
        ?? TryResolveBrokerExecutionSymbol(mapper, canonicalSymbol);

    private static bool IsExplicitOutrightOrStock(string symbol, SymbolSettingsStore? store)
    {
        var dash = symbol.IndexOf('-', StringComparison.Ordinal);
        if (dash > 0 && dash < symbol.Length - 1)
        {
            return true;
        }

        if (symbol.Length > 0 && symbol.All(char.IsDigit))
        {
            return true;
        }

        return store?.TryGet(symbol) is { AssetClass: SymbolAssetClass.Stock };
    }

    private static bool TryParseOutrightExpiry(string outrightInstrumentId, out string expiryYyyyMm)
    {
        expiryYyyyMm = string.Empty;
        var dash = outrightInstrumentId.IndexOf('-', StringComparison.Ordinal);
        if (dash <= 0 || dash >= outrightInstrumentId.Length - 1)
        {
            return false;
        }

        expiryYyyyMm = outrightInstrumentId[(dash + 1)..];
        return expiryYyyyMm.Length == 6;
    }

    private static bool IsBrokerMonthContract(string code)
    {
        if (code.Length < 4)
        {
            return false;
        }

        var c = code[^2];
        return c is >= 'A' and <= 'L' && char.IsDigit(code[^1]);
    }
}