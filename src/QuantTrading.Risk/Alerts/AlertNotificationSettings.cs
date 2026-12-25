namespace QuantTrading.Risk.Alerts;

using System.Text.Json;

public static class AlertNotificationSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static AlertNotificationDocument Load(string path)
    {
        if (!File.Exists(path))
        {
            return new AlertNotificationDocument();
        }

        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<AlertNotificationDocument>(json, JsonOptions)
            ?? new AlertNotificationDocument();
    }

    public static void Save(string path, AlertNotificationDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var writeOptions = new JsonSerializerOptions(JsonOptions) { WriteIndented = true };
        File.WriteAllText(path, JsonSerializer.Serialize(document, writeOptions));
    }

    public static AlertDispatcher CreateDispatcher(AlertNotificationDocument document, HttpClient? http = null)
    {
        http ??= new HttpClient();
        var notifiers = new List<IAlertNotifier>
        {
            new TelegramAlertNotifier(http, document.Telegram?.BotToken, document.Telegram?.ChatId),
            new LineAlertNotifier(http, document.Line?.ChannelAccessToken, document.Line?.TargetId),
            new SmtpEmailAlertNotifier(
                document.Email?.Host,
                document.Email?.Port ?? 587,
                document.Email?.EnableSsl ?? true,
                document.Email?.User,
                document.Email?.Password,
                document.Email?.From,
                document.Email?.To),
        };
        var min = Enum.TryParse<AlertSeverity>(document.MinimumSeverity, true, out var sev)
            ? sev
            : AlertSeverity.Warning;
        return new AlertDispatcher(
            notifiers.Where(n => IsEnabled(document, n.Channel)),
            min);
    }

    private static bool IsEnabled(AlertNotificationDocument document, string channel) =>
        channel switch
        {
            "telegram" => document.Telegram?.Enabled == true,
            "line" => document.Line?.Enabled == true,
            "email" => document.Email?.Enabled == true,
            _ => false,
        };
}

public sealed class AlertNotificationDocument
{
    public string Version { get; set; } = "1";

    public string MinimumSeverity { get; set; } = "Warning";

    public TelegramAlertSettings? Telegram { get; set; } = new();

    public LineAlertSettings? Line { get; set; } = new();

    public EmailAlertSettings? Email { get; set; } = new();
}

public sealed class TelegramAlertSettings
{
    public bool Enabled { get; set; }

    public string? BotToken { get; set; }

    public string? ChatId { get; set; }
}

public sealed class LineAlertSettings
{
    public bool Enabled { get; set; }

    public string? ChannelAccessToken { get; set; }

    public string? TargetId { get; set; }
}

public sealed class EmailAlertSettings
{
    public bool Enabled { get; set; }

    public string? Host { get; set; }

    public int Port { get; set; } = 587;

    public bool EnableSsl { get; set; } = true;

    public string? User { get; set; }

    public string? Password { get; set; }

    public string? From { get; set; }

    public string? To { get; set; }
}