namespace QuantTrading.Risk.Alerts;

using System.Net.Http.Json;
using System.Text.Json.Serialization;

public sealed class TelegramAlertNotifier : IAlertNotifier
{
    private readonly HttpClient _http;
    private readonly string? _botToken;
    private readonly string? _chatId;

    public TelegramAlertNotifier(HttpClient http, string? botToken, string? chatId)
    {
        _http = http;
        _botToken = string.IsNullOrWhiteSpace(botToken) ? null : botToken.Trim();
        _chatId = string.IsNullOrWhiteSpace(chatId) ? null : chatId.Trim();
    }

    public string Channel => "telegram";

    public bool IsConfigured => _botToken is not null && _chatId is not null;

    public async Task NotifyAsync(AlertMessage message, CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            return;
        }

        var text = $"[{message.Severity}] {message.Title}\n{message.Body}";
        var url = $"https://api.telegram.org/bot{_botToken}/sendMessage";
        using var response = await _http.PostAsJsonAsync(
            url,
            new TelegramSendMessageRequest { ChatId = _chatId!, Text = text },
            cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();
    }

    private sealed class TelegramSendMessageRequest
    {
        [JsonPropertyName("chat_id")]
        public required string ChatId { get; init; }

        [JsonPropertyName("text")]
        public required string Text { get; init; }
    }
}