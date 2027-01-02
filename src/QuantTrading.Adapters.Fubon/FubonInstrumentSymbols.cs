namespace QuantTrading.Adapters.Fubon;

using QuantTrading.Abstractions;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

/// <summary>REQ-000 broker symbol lookup at adapter edge.</summary>
public static class FubonInstrumentSymbols
{
    public static string? ResolveOrderSymbol(IInstrumentSpecificationSource specifications, InstrumentId instrumentId) =>
        specifications.TryGetBrokerOrderSymbol(instrumentId);

    public static string? ResolveMarketDataSymbol(IInstrumentSpecificationSource? specifications, InstrumentId instrumentId)
    {
        var resolved = specifications?.TryGetBrokerMarketDataSymbol(instrumentId);
        if (!string.IsNullOrWhiteSpace(resolved))
        {
            return resolved;
        }

        if (CalendarSpreadSymbol.TryParse(instrumentId, out var spread, out _))
        {
            var prefix = ResolveDefaultMarketDataPrefix(spread!.ProductRoot);
            return TaifexBrokerContractCodec.FormatCalendarSpreadMarketDataSymbol(
                prefix,
                spread.NearExpiryYyyyMm,
                spread.FarExpiryYyyyMm);
        }

        return instrumentId.Value;
    }

    private static string ResolveDefaultMarketDataPrefix(string productRoot) =>
        productRoot.Trim().ToUpperInvariant() switch
        {
            "TX" => "TXF",
            "MTX" or "MX" => "MXF",
            "TMF" or "TMX" => "TMF",
            "TE" => "EXF",
            "TF" => "FXF",
            var other => other,
        };
}