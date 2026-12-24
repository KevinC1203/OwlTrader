namespace QuantTrading.Adapters.Fubon;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

/// <summary>REQ-000 broker symbol lookup at adapter edge.</summary>
public static class FubonInstrumentSymbols
{
    public static string? ResolveOrderSymbol(IInstrumentSpecificationSource specifications, InstrumentId instrumentId) =>
        specifications.TryGetBrokerOrderSymbol(instrumentId);

    public static string? ResolveMarketDataSymbol(IInstrumentSpecificationSource? specifications, InstrumentId instrumentId) =>
        specifications?.TryGetBrokerMarketDataSymbol(instrumentId) ?? instrumentId.Value;
}