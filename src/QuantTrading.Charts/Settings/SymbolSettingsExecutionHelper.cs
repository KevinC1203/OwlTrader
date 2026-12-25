namespace QuantTrading.Charts.Settings;

using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public static class SymbolSettingsExecutionHelper
{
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