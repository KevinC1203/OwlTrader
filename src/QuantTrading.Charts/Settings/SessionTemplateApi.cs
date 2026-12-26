namespace QuantTrading.Charts.Settings;

using System.Text.Json;
using QuantTrading.Domain;

public static class SessionTemplateApi
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static object ToDto(SessionTemplateEntry entry) => new
    {
        id = entry.Id,
        label = entry.Label,
        sessionTimeZone = entry.SessionTimeZone,
        sessions = entry.Sessions.Select(SymbolSettingsJson.FromSession).ToList(),
    };

    public static async Task<SessionTemplateEntry> DeserializeAsync(Stream body, string idFromRoute, CancellationToken ct)
    {
        using var doc = await JsonDocument.ParseAsync(body, cancellationToken: ct).ConfigureAwait(false);
        var dto = doc.Deserialize<TemplateDto>(Options) ?? throw new InvalidDataException("Body required.");
        var id = string.IsNullOrWhiteSpace(dto.Id) ? idFromRoute : dto.Id;
        return new SessionTemplateEntry
        {
            Id = id.Trim(),
            Label = string.IsNullOrWhiteSpace(dto.Label) ? id.Trim() : dto.Label.Trim(),
            SessionTimeZone = string.IsNullOrWhiteSpace(dto.SessionTimeZone) ? "Asia/Taipei" : dto.SessionTimeZone,
            Sessions = (dto.Sessions ?? []).Select(SymbolSettingsJson.ToSession).ToList(),
        };
    }

    private sealed class TemplateDto
    {
        public string? Id { get; init; }

        public string? Label { get; init; }

        public string? SessionTimeZone { get; init; }

        public List<SymbolSettingsJson.SessionDto>? Sessions { get; init; }
    }
}