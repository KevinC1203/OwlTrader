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
        DateTimeOffset asOfUtc,
        IDataCatalog? metricsCatalog = null)
    {
        if (store?.TryGet(logicalSymbol) is not { IsContinuous: true } def)
        {
            return null;
        }

        var active = store.CreateContinuousResolver(metricsCatalog).ResolveActiveContract(def, asOfUtc);
        return active.OutrightInstrumentId;
    }

    /// <summary>
    /// Resolves a canonical or logical symbol to the internal outright instrument used for orders
    /// (e.g. MTX → MTX-202701, MXFA7 → MTX-202701). Shared by manual/on-chart orders and strategy live routing.
    /// </summary>
    public static string? TryResolveExecutableInstrumentIdWithBrokerMapping(
        SymbolMappingStore? mappings,
        string? brokerClientId,
        SymbolSettingsStore? store,
        string logicalSymbol,
        DateTimeOffset asOfUtc,
        string adapterId = "fubon",
        IDataCatalog? metricsCatalog = null)
    {
        if (!string.IsNullOrWhiteSpace(brokerClientId))
        {
            var manual = mappings?.TryGetManualOrderSymbol(brokerClientId, logicalSymbol);
            if (!string.IsNullOrWhiteSpace(manual))
            {
                return manual.Trim();
            }
        }

        return TryResolveExecutableInstrumentId(store, logicalSymbol, asOfUtc, adapterId, metricsCatalog);
    }

    public static string? TryResolveExecutableInstrumentId(
        SymbolSettingsStore? store,
        string logicalSymbol,
        DateTimeOffset asOfUtc,
        string adapterId = "fubon",
        IDataCatalog? metricsCatalog = null)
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
        var configuredExecution = !string.IsNullOrWhiteSpace(def?.ExecutionSymbol)
            ? def.ExecutionSymbol!.Trim()
            : mapper?.TryResolveExecutionSymbol(symbol, adapterId);
        if (!string.IsNullOrWhiteSpace(configuredExecution)
            && (TaiwanFuturesExecutableInstrument.IsBrokerMonthContract(configuredExecution)
                || TaiwanFuturesExecutableInstrument.IsExplicitCanonicalOutright(configuredExecution)))
        {
            if (TaiwanFuturesExecutableInstrument.TryNormalizeToCanonicalOutright(
                    configuredExecution,
                    asOfUtc,
                    out var fromConfigured,
                    symbolDef: def,
                    dictionary,
                    specs))
            {
                return fromConfigured;
            }

            return null;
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
            return TryResolveOutrightInstrumentId(store, symbol, asOfUtc, metricsCatalog);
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
        DateTimeOffset asOfUtc,
        IDataCatalog? metricsCatalog = null)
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
        var asOf = asOfUtc;

        if (def is not null && !string.IsNullOrWhiteSpace(def.ExecutionSymbol))
        {
            var fromExecution = TryResolveMarketDataFromExecutionSymbol(
                def.ExecutionSymbol.Trim(),
                dictionary,
                specs,
                store,
                symbol,
                asOf,
                metricsCatalog);
            if (!string.IsNullOrWhiteSpace(fromExecution))
            {
                return fromExecution;
            }
        }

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
            var active = store.CreateContinuousResolver(metricsCatalog).ResolveActiveContract(continuousDef, asOfUtc);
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

        var outright = TryResolveExecutableInstrumentId(store, symbol, asOfUtc, metricsCatalog: metricsCatalog);
        if (outright is not null
            && TaiwanFuturesExecutableInstrument.TryParseCanonicalOutright(outright, out _, out var yyyyMm))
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

    private static string? TryResolveMarketDataFromExecutionSymbol(
        string executionSymbol,
        Func<string, SymbolDictionaryEntry?>? dictionary,
        TaifexInstrumentSpecificationSource? specs,
        SymbolSettingsStore? store,
        string logicalSymbol,
        DateTimeOffset asOfUtc,
        IDataCatalog? metricsCatalog)
    {
        if (TaiwanFuturesExecutableInstrument.IsAllDigitStock(executionSymbol))
        {
            return executionSymbol;
        }

        if (TaiwanFuturesExecutableInstrument.IsBrokerMonthContract(executionSymbol))
        {
            return executionSymbol;
        }

        if (TaiwanFuturesExecutableInstrument.IsExplicitCanonicalOutright(executionSymbol))
        {
            var broker = TaiwanFuturesExecutableInstrument.TryCanonicalOutrightToBrokerMonthCode(
                executionSymbol,
                dictionary,
                specs);
            if (!string.IsNullOrWhiteSpace(broker))
            {
                return broker;
            }
        }

        var outright = TryResolveExecutableInstrumentId(store, logicalSymbol, asOfUtc, metricsCatalog: metricsCatalog);
        if (outright is not null
            && TaiwanFuturesExecutableInstrument.TryParseCanonicalOutright(outright, out _, out var yyyyMm))
        {
            var prefix = SelectEnabledBrokerDataSourceCode(store?.CreateCanonicalMapper(), logicalSymbol)
                ?? specs?.TryGetBrokerMarketDataSymbol(new InstrumentId(outright));
            if (!string.IsNullOrWhiteSpace(prefix)
                && !TaiwanFuturesExecutableInstrument.IsBrokerMonthContract(prefix))
            {
                return TaifexBrokerContractCodec.FormatMarketDataSymbol(prefix, yyyyMm);
            }

            var fromOutright = TaiwanFuturesExecutableInstrument.TryCanonicalOutrightToBrokerMonthCode(
                outright,
                dictionary,
                specs);
            if (!string.IsNullOrWhiteSpace(fromOutright))
            {
                return fromOutright;
            }
        }

        return null;
    }
}