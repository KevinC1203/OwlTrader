namespace QuantTrading.Charts;

public static class ChartStrategyCatalog
{
    public static IReadOnlyList<ChartRegisteredStrategyDto> RegisteredStrategies { get; } =
    [
        new("limit-on-first-trade", "Limit on first trade", "Places one limit buy on the first trade tick."),
        new("limit-next-bar", "Limit next bar", "Alias of limit-on-first-trade for legacy profiles."),
        new("noop", "No operation", "Subscribes to data without placing orders."),
    ];
}

public sealed record ChartRegisteredStrategyDto(string Id, string DisplayName, string Description);