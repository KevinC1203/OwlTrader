namespace QuantTrading.Abstractions.RuntimeLogging;

public static class RuntimeLogExtensions
{
    public static void LogSystem(
        this IRuntimeLogSink? sink,
        RuntimeLogLevel level,
        string source,
        string message,
        object? detail = null)
    {
        sink?.Append(RuntimeLogCategory.System, level, source, message, detail);
    }

    public static void LogApi(
        this IRuntimeLogSink? sink,
        RuntimeLogLevel level,
        string source,
        string message,
        object? detail = null)
    {
        sink?.Append(RuntimeLogCategory.Api, level, source, message, detail);
    }

    public static void LogStrategy(
        this IRuntimeLogSink? sink,
        RuntimeLogLevel level,
        string source,
        string message,
        object? detail = null)
    {
        sink?.Append(RuntimeLogCategory.Strategy, level, source, message, detail);
    }
}