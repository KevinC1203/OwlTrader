namespace QuantTrading.Charts.Logging;

using Microsoft.Extensions.Logging;
using QuantTrading.Abstractions.RuntimeLogging;

public sealed class RuntimeLoggingLoggerProvider : ILoggerProvider
{
    private readonly IRuntimeLogSink _sink;

    public RuntimeLoggingLoggerProvider(IRuntimeLogSink sink)
    {
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
    }

    public ILogger CreateLogger(string categoryName) => new RuntimeLogger(_sink, categoryName);

    public void Dispose()
    {
    }

    private sealed class RuntimeLogger : ILogger
    {
        private readonly IRuntimeLogSink _sink;
        private readonly string _category;

        public RuntimeLogger(IRuntimeLogSink sink, string category)
        {
            _sink = sink;
            _category = category;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel)
        {
            if (logLevel == LogLevel.None)
            {
                return false;
            }

            if (_category.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
                || _category.StartsWith("Microsoft.Hosting", StringComparison.Ordinal)
                || _category.StartsWith("Microsoft.Extensions.Http", StringComparison.Ordinal))
            {
                return false;
            }

            return true;
        }

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var message = formatter(state, exception);
            if (exception is not null)
            {
                message = $"{message} ({exception.GetType().Name}: {exception.Message})";
            }

            var category = RuntimeLogNamespaceClassifier.Classify(_category);
            var mapped = RuntimeLogNamespaceClassifier.MapLevel(logLevel);
            var source = ShortenCategory(_category);
            _sink.Append(category, mapped, source, message);
        }

        private static string ShortenCategory(string category)
        {
            const string prefix = "QuantTrading.";
            if (category.StartsWith(prefix, StringComparison.Ordinal))
            {
                return category[prefix.Length..];
            }

            return category.Length > 48 ? category[^48..] : category;
        }
    }
}