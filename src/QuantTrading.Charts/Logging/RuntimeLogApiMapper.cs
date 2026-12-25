namespace QuantTrading.Charts.Logging;

using Microsoft.AspNetCore.Http;
using QuantTrading.Abstractions.RuntimeLogging;

public static class RuntimeLogApiMapper
{
    public static RuntimeLogQueryOptions ParseQuery(IQueryCollection query)
    {
        var categoryRaw = query["category"].ToString();
        var levelRaw = query["level"].ToString();
        _ = long.TryParse(query["sinceId"], out var sinceId);
        var limit = int.TryParse(query["limit"], out var parsedLimit) ? parsedLimit : 500;
        var search = query["q"].ToString();

        return new RuntimeLogQueryOptions(
            ParseCategory(categoryRaw),
            ParseMinLevel(levelRaw),
            sinceId,
            limit,
            string.IsNullOrWhiteSpace(search) ? null : search);
    }

    public static object ToDto(RuntimeLogEntry entry)
    {
        return new
        {
            id = entry.Id,
            timestampUtc = entry.TimestampUtc.ToString("O"),
            category = ToCategorySlug(entry.Category),
            level = entry.Level.ToString().ToLowerInvariant(),
            source = entry.Source,
            message = entry.Message,
            detail = entry.Detail,
        };
    }

    public static object ToListResponse(IRuntimeLogSink store, RuntimeLogQueryOptions options)
    {
        var entries = store.Query(options);
        return new
        {
            latestId = store.LatestId,
            entries = entries.Select(ToDto).ToList(),
        };
    }

    public static RuntimeLogCategory? ParseCategory(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return raw.ToLowerInvariant() switch
        {
            "system" => RuntimeLogCategory.System,
            "api" => RuntimeLogCategory.Api,
            "strategy" => RuntimeLogCategory.Strategy,
            _ => throw new ArgumentException($"Unknown log category: {raw}"),
        };
    }

    public static RuntimeLogLevel? ParseMinLevel(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return raw.ToLowerInvariant() switch
        {
            "debug" => RuntimeLogLevel.Debug,
            "info" => RuntimeLogLevel.Info,
            "warn" => RuntimeLogLevel.Warn,
            "error" => RuntimeLogLevel.Error,
            _ => throw new ArgumentException($"Unknown log level filter: {raw}"),
        };
    }

    public static string ToCategorySlug(RuntimeLogCategory category) =>
        category switch
        {
            RuntimeLogCategory.System => "system",
            RuntimeLogCategory.Api => "api",
            RuntimeLogCategory.Strategy => "strategy",
            _ => "system",
        };
}