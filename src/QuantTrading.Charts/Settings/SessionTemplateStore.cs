namespace QuantTrading.Charts.Settings;

using System.Text.Json;
using QuantTrading.Domain;

public sealed class SessionTemplateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly string _path;
    private readonly object _gate = new();
    private Dictionary<string, SessionTemplateEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

    public SessionTemplateStore(string repoRoot, string? templatesPath = null)
    {
        _path = templatesPath ?? Path.Combine(repoRoot, "config", "session-templates.json");
        Reload();
    }

    public void Reload()
    {
        lock (_gate)
        {
            if (!File.Exists(_path))
            {
                _entries = SessionTemplateDefaults.Build().ToDictionary(e => e.Id, StringComparer.OrdinalIgnoreCase);
                Persist();
                return;
            }

            var root = JsonSerializer.Deserialize<FileRoot>(File.ReadAllText(_path), JsonOptions);
            _entries = (root?.Templates ?? [])
                .Where(t => !string.IsNullOrWhiteSpace(t.Id))
                .ToDictionary(t => t.Id!, t => ToDomain(t), StringComparer.OrdinalIgnoreCase);
        }
    }

    public IReadOnlyList<SessionTemplateEntry> List()
    {
        lock (_gate)
        {
            return _entries.Values.OrderBy(e => e.Id, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    public SessionTemplateEntry? TryGet(string id)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(id.Trim(), out var e) ? e : null;
        }
    }

    public void Save(SessionTemplateEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Id))
        {
            throw new InvalidDataException("Session template id is required.");
        }

        lock (_gate)
        {
            _entries[entry.Id.Trim()] = entry with { Id = entry.Id.Trim() };
            Persist();
        }
    }

    public void Delete(string id)
    {
        lock (_gate)
        {
            if (!_entries.Remove(id.Trim()))
            {
                throw new InvalidOperationException($"Session template '{id}' was not found.");
            }

            Persist();
        }
    }

    private void Persist()
    {
        var root = new FileRoot
        {
            Version = "1",
            Templates = _entries.Values.OrderBy(e => e.Id, StringComparer.OrdinalIgnoreCase).Select(FromDomain).ToList(),
        };
        AtomicFileWriter.WriteAllText(_path, JsonSerializer.Serialize(root, JsonOptions));
    }

    private sealed class FileRoot
    {
        public string? Version { get; init; }

        public List<TemplateDto>? Templates { get; init; }
    }

    private sealed class TemplateDto
    {
        public string? Id { get; init; }

        public string? Label { get; init; }

        public string? SessionTimeZone { get; init; }

        public List<SymbolSettingsJson.SessionDto>? Sessions { get; init; }
    }

    private static SessionTemplateEntry ToDomain(TemplateDto dto) => new()
    {
        Id = dto.Id!,
        Label = dto.Label ?? dto.Id!,
        SessionTimeZone = string.IsNullOrWhiteSpace(dto.SessionTimeZone) ? "Asia/Taipei" : dto.SessionTimeZone,
        Sessions = (dto.Sessions ?? []).Select(SymbolSettingsJson.ToSession).ToList(),
    };

    private static TemplateDto FromDomain(SessionTemplateEntry entry) => new()
    {
        Id = entry.Id,
        Label = entry.Label,
        SessionTimeZone = entry.SessionTimeZone,
        Sessions = entry.Sessions.Select(SymbolSettingsJson.FromSession).ToList(),
    };
}

public sealed record SessionTemplateEntry
{
    public required string Id { get; init; }

    public required string Label { get; init; }

    public string SessionTimeZone { get; init; } = "Asia/Taipei";

    public IReadOnlyList<TradingSessionRule> Sessions { get; init; } = [];
}

public static class SessionTemplateDefaults
{
    public static IReadOnlyList<SessionTemplateEntry> Build() =>
    [
        new()
        {
            Id = "taifex-day",
            Label = "TAIFEX 日盤 (08:45–13:45)",
            Sessions =
            [
                new()
                {
                    OpenDay = DayOfWeek.Monday,
                    OpenTime = new TimeOnly(8, 45),
                    CloseDay = DayOfWeek.Monday,
                    CloseTime = new TimeOnly(13, 45),
                    SessionEnd = true,
                    Label = "日盤",
                },
            ],
        },
        new()
        {
            Id = "taifex-full",
            Label = "TAIFEX 全日盤 (日+夜)",
            Sessions =
            [
                new()
                {
                    OpenDay = DayOfWeek.Monday,
                    OpenTime = new TimeOnly(8, 45),
                    CloseDay = DayOfWeek.Monday,
                    CloseTime = new TimeOnly(13, 45),
                    SessionEnd = true,
                    Label = "日盤",
                },
                new()
                {
                    OpenDay = DayOfWeek.Monday,
                    OpenTime = new TimeOnly(15, 0),
                    CloseDay = DayOfWeek.Tuesday,
                    CloseTime = new TimeOnly(5, 0),
                    SessionEnd = false,
                    Label = "夜盤",
                },
            ],
        },
        new()
        {
            Id = "tw-stock",
            Label = "台股現貨 (09:00–13:30)",
            Sessions =
            [
                new()
                {
                    OpenDay = DayOfWeek.Monday,
                    OpenTime = new TimeOnly(9, 0),
                    CloseDay = DayOfWeek.Monday,
                    CloseTime = new TimeOnly(13, 30),
                    SessionEnd = true,
                    Label = "現貨",
                },
            ],
        },
    ];
}