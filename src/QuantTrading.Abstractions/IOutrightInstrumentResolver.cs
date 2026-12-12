namespace QuantTrading.Abstractions;

using QuantTrading.Domain;

/// <summary>Maps continuous research symbols to tradable outright contracts (REQ-006, ADR-004).</summary>
public interface IOutrightInstrumentResolver
{
    InstrumentId ResolveOutright(InstrumentId logicalInstrumentId, DateOnly tradingDay);
}