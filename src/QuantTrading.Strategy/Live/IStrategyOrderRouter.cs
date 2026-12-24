namespace QuantTrading.Strategy.Live;

using QuantTrading.Domain;

public interface IStrategyOrderRouter
{
    Task RouteIntentsAsync(
        string strategyEntryId,
        IReadOnlyList<StrategyOrderIntent> intents,
        decimal referencePrice,
        CancellationToken cancellationToken);
}

public sealed record StrategyOrderRouterContext(
    AccountId AccountId,
    StrategyId StrategyId,
    string SignalInstrumentId,
    bool ContinuousRolloverEnabled,
    int RolloverDaysBeforeSettlement,
    string? ExecutionInstrumentId,
    decimal QuantityMultiplier,
    bool VirtualPositionManagementEnabled,
    string ExecutionMode);