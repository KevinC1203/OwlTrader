namespace QuantTrading.Strategy.Live;

public sealed record StrategyOrderSubmitResult(
    bool Accepted,
    decimal FilledExecutionQuantity,
    string? ErrorCode,
    string? Message,
    bool IsWarning = false)
{
    public static StrategyOrderSubmitResult Success(decimal filledExecutionQuantity) =>
        new(true, filledExecutionQuantity, null, null);

    public static StrategyOrderSubmitResult Failure(string? errorCode, string? message) =>
        new(false, 0m, errorCode, message);

    public static StrategyOrderSubmitResult Unconfirmed(string? errorCode, string? message) =>
        new(false, 0m, errorCode, message, IsWarning: true);
}