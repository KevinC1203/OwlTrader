namespace QuantTrading.Charts.Logging;

using QuantTrading.Abstractions.RuntimeLogging;

internal static class RuntimeLogNamespaceClassifier
{
    public static RuntimeLogCategory Classify(string categoryName)
    {
        if (string.IsNullOrWhiteSpace(categoryName))
        {
            return RuntimeLogCategory.System;
        }

        if (categoryName.StartsWith("QuantTrading.Strategy", StringComparison.Ordinal)
            || categoryName.Contains(".Strategy.", StringComparison.Ordinal)
            || categoryName.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal))
        {
            return RuntimeLogCategory.Strategy;
        }

        if (categoryName.StartsWith("QuantTrading.Adapters", StringComparison.Ordinal)
            || categoryName.Contains("Fubon", StringComparison.OrdinalIgnoreCase)
            || categoryName.StartsWith("QuantTrading.Execution", StringComparison.Ordinal)
            || categoryName.StartsWith("QuantTrading.DataEngine", StringComparison.Ordinal)
            || categoryName.Contains(".Broker", StringComparison.OrdinalIgnoreCase)
            || categoryName.Contains("MarketData", StringComparison.OrdinalIgnoreCase))
        {
            return RuntimeLogCategory.Api;
        }

        return RuntimeLogCategory.System;
    }

    public static RuntimeLogLevel MapLevel(Microsoft.Extensions.Logging.LogLevel level) =>
        level switch
        {
            Microsoft.Extensions.Logging.LogLevel.Trace => RuntimeLogLevel.Debug,
            Microsoft.Extensions.Logging.LogLevel.Debug => RuntimeLogLevel.Debug,
            Microsoft.Extensions.Logging.LogLevel.Information => RuntimeLogLevel.Info,
            Microsoft.Extensions.Logging.LogLevel.Warning => RuntimeLogLevel.Warn,
            Microsoft.Extensions.Logging.LogLevel.Error => RuntimeLogLevel.Error,
            Microsoft.Extensions.Logging.LogLevel.Critical => RuntimeLogLevel.Error,
            _ => RuntimeLogLevel.Info,
        };
}