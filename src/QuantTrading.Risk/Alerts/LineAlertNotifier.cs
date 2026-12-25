namespace QuantTrading.Risk.Alerts;

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

public sealed class LineAlertNotifier : IAlertNotifier
{
    private readonly HttpClient _http;
    private readonly string? _accessToken;
    private readonly string? _targetId;

    public LineAlertNotifier(HttpClient http, string? accessToken, string? targetId)
    {
        _http = http;
        _accessToken = string.IsNullOrWhiteSpace(accessToken) ? null : accessToken.Trim();
        _targetId = string.IsNullOrWhiteSpace(targetId) ? null : targetId.Trim();
    }

    public string Channel => "line";

    public bool IsConfigured => _accessToken is not null && _targetId is not null;

    public async Task NotifyAsync(AlertMessage message, CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            return;
        }

        var text = $"[{message.Severity}] {message.Title}\n{message.Body}";
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.line.me/v2/bot/message/push");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
        request.Content = JsonContent.Create(new LinePushRequest
        {
            To = _targetId!,
            Messages = [new LineTextMessage { Text = text }],
        });
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();
    }

    private sealed class LinePushRequest
    {
        [JsonPropertyName("to")]
        public required string To { get; init; }

        [JsonPropertyName("messages")]
        public required IReadOnlyList<LineTextMessage> Messages { get; init; }
    }

    private sealed class LineTextMessage
    {
        [JsonPropertyName("type")]
        public string Type => "text";

        [JsonPropertyName("text")]
        public required string Text { get; init; }
    }
}