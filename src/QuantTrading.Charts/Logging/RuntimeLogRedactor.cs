using System.Text.Json;
using System.Text.RegularExpressions;

namespace QuantTrading.Charts.Logging;

internal static partial class RuntimeLogRedactor
{
    private static readonly string[] SensitiveKeyFragments =
    [
        "password",
        "passwd",
        "secret",
        "apikey",
        "api_key",
        "token",
        "certificate",
        "credential",
        "idnumber",
        "nationalid",
        "personid",
        "personalid",
    ];

    [GeneratedRegex(@"(?i)(password|passwd|api[_-]?key|secret|token|certificate)\s*[:=]\s*([^\s,;""']+)", RegexOptions.Compiled)]
    private static partial Regex InlineSecretRegex();

    public static string RedactMessage(string message)
    {
        if (string.IsNullOrEmpty(message))
        {
            return message;
        }

        return InlineSecretRegex().Replace(message, m => $"{m.Groups[1].Value}=***");
    }

    public static object? RedactDetail(object? detail)
    {
        if (detail is null)
        {
            return null;
        }

        if (detail is string text)
        {
            return RedactMessage(text);
        }

        try
        {
            var node = JsonSerializer.SerializeToNode(detail);
            if (node is null)
            {
                return detail;
            }

            RedactJsonNode(node);
            return node;
        }
        catch (NotSupportedException)
        {
            return RedactMessage(detail.ToString() ?? string.Empty);
        }
    }

    private static void RedactJsonNode(System.Text.Json.Nodes.JsonNode node)
    {
        if (node is System.Text.Json.Nodes.JsonObject obj)
        {
            foreach (var key in obj.ToList())
            {
                if (key.Key is { } name && IsSensitiveKey(name))
                {
                    obj[name] = "***";
                    continue;
                }

                if (key.Value is not null)
                {
                    RedactJsonNode(key.Value);
                }
            }

            return;
        }

        if (node is System.Text.Json.Nodes.JsonArray arr)
        {
            foreach (var child in arr)
            {
                if (child is not null)
                {
                    RedactJsonNode(child);
                }
            }
        }
    }

    private static bool IsSensitiveKey(string key)
    {
        var normalized = key.Replace("_", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal);
        foreach (var fragment in SensitiveKeyFragments)
        {
            if (normalized.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}