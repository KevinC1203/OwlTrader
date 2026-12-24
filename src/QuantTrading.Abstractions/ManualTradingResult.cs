namespace QuantTrading.Abstractions;

/// <summary>Outcome of a manual chart/UI order or cancel command after the core loop has processed it.</summary>
public sealed record ManualTradingResult(
    bool Accepted,
    string? OrderId = null,
    string? ErrorCode = null,
    string? Message = null)
{
    public static ManualTradingResult Accept(string orderId) => new(true, OrderId: orderId);

    public static ManualTradingResult Reject(string errorCode, string message) =>
        new(false, ErrorCode: errorCode, Message: message);
}