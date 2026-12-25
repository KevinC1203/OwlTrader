namespace QuantTrading.Adapters.Fubon;

/// <summary>Parsed multi-level order book snapshot from Fubon futopt <c>books</c> WebSocket JSON.</summary>
public sealed record FubonNeoDepthSnapshot(
    string InstrumentId,
    decimal Ltp,
    IReadOnlyList<FubonNeoDepthLevel> Bids,
    IReadOnlyList<FubonNeoDepthLevel> Asks,
    long TimeUtcSec);

public sealed record FubonNeoDepthLevel(decimal Price, decimal Size);