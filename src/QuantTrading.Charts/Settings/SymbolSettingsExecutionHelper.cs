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
    /// (e.g. MTX → MTX-202701, MXFA7 → MTX-202701). Shared by manual/on-chart orders and strategy live routing.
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
        var def = store?.TryGet(symbol);
        var specs = store?.TryCreateInstrumentSpecifications();
        Func<string, SymbolDictionaryEntry?>? dictionary = store?.Dictionary is null
            ? null
            : store.Dictionary.TryGet;

        if (TryResolveConfiguredExecutionSymbol(def, store, symbol, asOfUtc, adapterId, specs, dictionary, out var fromConfig))
        {
            return fromConfig;
        }

        if (TaiwanFuturesExecutableInstrument.IsAllDigitStock(symbol))
        {
            return symbol;
        }

        if (TaiwanFuturesExecutableInstrument.IsExplicitCanonicalOutright(symbol)
            && TaiwanFuturesExecutableInstrument.TryNormalizeToCanonicalOutright(
                symbol, asOfUtc, out var explicitOutright, def, dictionary, specs))
        {
            return explicitOutright;
        }

        if (TaiwanFuturesExecutableInstrument.IsBrokerMonthContract(symbol)
            && TaiwanFuturesExecutableInstrument.TryNormalizeToCanonicalOutright(
                symbol, asOfUtc, out var brokerOutright, def, dictionary, specs))
        {
            return brokerOutright;
        }

        if (def is { IsContinuous: true })
        {
            return TryResolveOutrightInstrumentId(store, symbol, asOfUtc);
        }

        if (def is { StorageSourceId: { Length: > 0 } source }
            && !string.Equals(source, "taifex", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(source, "fubon", StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(def.ExecutionSymbol))
        {
            return null;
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
        var def = store?.TryGet(symbol);
        var specs = store?.TryCreateInstrumentSpecifications();
        Func<string, SymbolDictionaryEntry?>? dictionary = store?.Dictionary is null
            ? null
            : store.Dictionary.TryGet;
        var mapper = store?.CreateCanonicalMapper();

        if (TaiwanFuturesExecutableInstrument.IsExplicitCanonicalOutright(symbol))
        {
            var broker = TaiwanFuturesExecutableInstrument.TryCanonicalOutrightToBrokerMonthCode(
                symbol,
                dictionary,
                specs);
            if (!string.IsNullOrWhiteSpace(broker))
            {
                return broker;
            }
        }

        if (store?.TryGet(symbol) is { IsContinuous: true } continuousDef)
        {
            var active = store.CreateContinuousResolver().ResolveActiveContract(continuousDef, asOfUtc);
            var fromSources = TryResolveBrokerMarketDataPrefix(mapper, symbol);
            if (fromSources is not null
                && !TaiwanFuturesExecutableInstrument.IsBrokerMonthContract(fromSources)
                && TaiwanFuturesExecutableInstrument.TryParseCanonicalOutright(active.CanonicalContractId, out _, out var expiry))
            {
                return TaifexBrokerContractCodec.FormatMarketDataSymbol(fromSources, expiry);
            }

            return active.BrokerMarketDataSymbol ?? active.CanonicalContractId;
        }

        var brokerPrefix = SelectEnabledBrokerDataSourceCode(mapper, symbol)
            ?? TryResolveBrokerExecutionSymbol(mapper, symbol);
        if (string.IsNullOrWhiteSpace(brokerPrefix))
        {
            return null;
        }

        if (TaiwanFuturesExecutableInstrument.IsBrokerMonthContract(brokerPrefix))
        {
            return brokerPrefix;
        }

        var outright = TryResolveExecutableInstrumentId(store, symbol, asOfUtc);
        if (outright is not null
            && TaiwanFuturesExecutableInstrument.TryParseCanonicalOutright(outright, out _, out var yyyyMm))
        {
            return TaifexBrokerContractCodec.FormatMarketDataSymbol(brokerPrefix, yyyyMm);
        }

        return brokerPrefix;
    }

    public static decimal ResolveBigPointValue(SymbolSettingsStore? store, string symbol, decimal fallback) =>
        store?.TryGet(symbol)?.BigPointValue ?? fallback;

    private static bool TryResolveConfiguredExecutionSymbol(
        SymbolDefinition? def,
        SymbolSettingsStore? store,
        string symbol,
        DateTimeOffset asOfUtc,
        string adapterId,
        TaifexInstrumentSpecificationSource? specs,
        Func<string, SymbolDictionaryEntry?>? dictionary,
        out string? canonicalOutright)
    {
        canonicalOutright = null;
        var mapper = store?.CreateCanonicalMapper();
        var configured = !string.IsNullOrWhiteSpace(def?.ExecutionSymbol)
            ? def.ExecutionSymbol!.Trim()
            : mapper?.TryResolveExecutionSymbol(symbol, adapterId);
        if (string.IsNullOrWhiteSpace(configured))
        {
            return false;
        }

        if (TaiwanFuturesExecutableInstrument.TryNormalizeToCanonicalOutright(
                configured,
                asOfUtc,
                out var normalized,
                def,
                dictionary,
                specs))
        {
            canonicalOutright = normalized;
            return true;
        }

        return false;
    }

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
}