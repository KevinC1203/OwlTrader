namespace QuantTrading.Strategy.Execution;

public sealed record OrderSymbolMapping(
    string SignalInstrumentId,
    string ExecutionInstrumentId,
    decimal QuantityMultiplier);

public sealed class OrderSymbolMapper
{
    private readonly OrderSymbolMapping _mapping;

    public OrderSymbolMapper(OrderSymbolMapping mapping) => _mapping = mapping;

    public string MapExecutionSymbol(string signalInstrumentId) =>
        string.IsNullOrWhiteSpace(_mapping.ExecutionInstrumentId)
            ? signalInstrumentId
            : _mapping.ExecutionInstrumentId;

    public int MapQuantity(int signalQuantity) =>
        (int)Math.Max(1, Math.Round(signalQuantity * _mapping.QuantityMultiplier, MidpointRounding.AwayFromZero));
}