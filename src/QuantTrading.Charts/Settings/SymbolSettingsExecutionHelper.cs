namespace QuantTrading.Charts.Settings;

using QuantTrading.Abstractions;
using QuantTrading.Domain;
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

    public static string? TryResolveMarketDataInstrumentId(
        SymbolSettingsStore? store,
        string logicalSymbol,
        DateTimeOffset asOfUtc)
    {
        var mapper = store?.CreateCanonicalMapper();
        var mapped = TryResolveBrokerExecutionSymbol(mapper, logicalSymbol);
        if (!string.IsNullOrWhiteSpace(mapped))
        {
            return mapped;
        }

        if (store?.TryGet(logicalSymbol) is not { IsContinuous: true } def)
        {
            return null;
        }

        var active = store.CreateContinuousResolver().ResolveActiveContract(def, asOfUtc);
        return active.BrokerMarketDataSymbol ?? active.OutrightInstrumentId;
    }

    public static decimal ResolveBigPointValue(SymbolSettingsStore? store, string symbol, decimal fallback) =>
        store?.TryGet(symbol)?.BigPointValue ?? fallback;
}