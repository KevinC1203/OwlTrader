namespace QuantTrading.DataCatalog.Import;

using System.Text.Json;

public static class ImportProfileLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static MarketDataImportProfile LoadFromFile(string profilePath)
    {
        if (string.IsNullOrWhiteSpace(profilePath))
        {
            throw new ArgumentException("Profile path is required.", nameof(profilePath));
        }

        if (!File.Exists(profilePath))
        {
            throw new FileNotFoundException("Import profile file was not found.", profilePath);
        }

        var json = File.ReadAllText(profilePath);
        var doc = JsonSerializer.Deserialize<MarketDataImportProfileDto>(json, JsonOptions)
            ?? throw new InvalidDataException($"Invalid import profile JSON: {profilePath}");
        return ValidateAndMap(doc, profilePath);
    }

    public static MarketDataImportProfile LoadById(string profilesDirectory, string profileId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profilesDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(profileId);
        var path = Path.Combine(profilesDirectory, $"{profileId}.json");
        if (!File.Exists(path))
        {
            path = Directory.EnumerateFiles(profilesDirectory, "*.json", SearchOption.TopDirectoryOnly)
                .FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), profileId, StringComparison.OrdinalIgnoreCase))
                ?? throw new FileNotFoundException($"Import profile '{profileId}' was not found under {profilesDirectory}.");
        }

        return LoadFromFile(path);
    }

    public static IReadOnlyList<MarketDataImportProfile> LoadAllFromDirectory(string profilesDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profilesDirectory);
        if (!Directory.Exists(profilesDirectory))
        {
            throw new DirectoryNotFoundException($"Import profiles directory not found: {profilesDirectory}");
        }

        var profiles = new List<MarketDataImportProfile>();
        foreach (var file in Directory.EnumerateFiles(profilesDirectory, "*.json", SearchOption.TopDirectoryOnly))
        {
            if (string.Equals(Path.GetFileName(file), "README.md", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            profiles.Add(LoadFromFile(file));
        }

        return profiles.OrderBy(p => p.ProfileId, StringComparer.Ordinal).ToList();
    }

    private static MarketDataImportProfile ValidateAndMap(MarketDataImportProfileDto dto, string profilePath)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(dto.ProfileId))
        {
            errors.Add("profileId is required.");
        }

        if (string.IsNullOrWhiteSpace(dto.TargetKind))
        {
            errors.Add("targetKind is required.");
        }

        var kind = dto.TargetKind?.Trim().ToLowerInvariant();
        if (kind is not ("tick" or "bar"))
        {
            errors.Add("targetKind must be 'tick' or 'bar'.");
        }

        if (kind == "bar" && string.IsNullOrWhiteSpace(dto.BarType))
        {
            errors.Add("barType is required when targetKind is bar.");
        }

        if (kind == "bar" && dto.BarType is not ("1m" or "1d"))
        {
            errors.Add("barType must be '1m' or '1d' when targetKind is bar.");
        }

        if (string.IsNullOrWhiteSpace(dto.Delimiter))
        {
            errors.Add("delimiter is required.");
        }

        if (dto.HasHeader is null)
        {
            errors.Add("hasHeader is required.");
        }

        if (dto.Timestamp is null || string.IsNullOrWhiteSpace(dto.Timestamp.Column) || string.IsNullOrWhiteSpace(dto.Timestamp.Kind))
        {
            errors.Add("timestamp.column and timestamp.kind are required.");
        }

        var tsKind = dto.Timestamp?.Kind?.Trim().ToLowerInvariant();
        if (tsKind is not null && tsKind is not ("unix_ns" or "unix_ms" or "iso8601"))
        {
            errors.Add("timestamp.kind must be unix_ns, unix_ms, or iso8601.");
        }

        if (kind == "bar")
        {
            if (string.IsNullOrWhiteSpace(dto.TimestampConvention))
            {
                errors.Add("timestampConvention is required for bar imports.");
            }

            if (dto.Columns is null
                || string.IsNullOrWhiteSpace(dto.Columns.Open)
                || string.IsNullOrWhiteSpace(dto.Columns.High)
                || string.IsNullOrWhiteSpace(dto.Columns.Low)
                || string.IsNullOrWhiteSpace(dto.Columns.Close)
                || string.IsNullOrWhiteSpace(dto.Columns.Volume))
            {
                errors.Add("columns open/high/low/close/volume are required for bar imports.");
            }
        }

        if (kind == "tick")
        {
            if (dto.Columns is null
                || string.IsNullOrWhiteSpace(dto.Columns.Price)
                || string.IsNullOrWhiteSpace(dto.Columns.Quantity))
            {
                errors.Add("columns price and quantity are required for tick imports.");
            }
        }

        if (errors.Count > 0)
        {
            throw new InvalidDataException($"Import profile '{profilePath}' is invalid: {string.Join(' ', errors)}");
        }

        return new MarketDataImportProfile
        {
            ProfileId = dto.ProfileId!,
            TargetKind = kind!,
            BarType = dto.BarType,
            Delimiter = dto.Delimiter!,
            HasHeader = dto.HasHeader!.Value,
            Encoding = dto.Encoding,
            TimestampConvention = dto.TimestampConvention,
            Timestamp = new TimestampProfile
            {
                Column = dto.Timestamp!.Column!,
                Kind = tsKind!,
                TimeZone = dto.Timestamp.TimeZone,
            },
            Columns = new ColumnProfile
            {
                Open = dto.Columns?.Open,
                High = dto.Columns?.High,
                Low = dto.Columns?.Low,
                Close = dto.Columns?.Close,
                Volume = dto.Columns?.Volume,
                Price = dto.Columns?.Price,
                Quantity = dto.Columns?.Quantity,
                ReceiveTimestamp = dto.Columns?.ReceiveTimestamp,
            },
            InstrumentColumn = dto.InstrumentColumn,
        };
    }

    private sealed class MarketDataImportProfileDto
    {
        public string? ProfileId { get; init; }

        public string? TargetKind { get; init; }

        public string? BarType { get; init; }

        public string? Delimiter { get; init; }

        public bool? HasHeader { get; init; }

        public string? Encoding { get; init; }

        public string? TimestampConvention { get; init; }

        public TimestampProfileDto? Timestamp { get; init; }

        public ColumnProfileDto? Columns { get; init; }

        public string? InstrumentColumn { get; init; }
    }

    private sealed class TimestampProfileDto
    {
        public string? Column { get; init; }

        public string? Kind { get; init; }

        public string? TimeZone { get; init; }
    }

    private sealed class ColumnProfileDto
    {
        public string? Open { get; init; }

        public string? High { get; init; }

        public string? Low { get; init; }

        public string? Close { get; init; }

        public string? Volume { get; init; }

        public string? Price { get; init; }

        public string? Quantity { get; init; }

        public string? ReceiveTimestamp { get; init; }
    }
}