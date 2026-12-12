namespace QuantTrading.DataCatalog.Import;

using System.Globalization;
using System.Text;
using QuantTrading.Domain;

public sealed class DelimitedMarketDataParser
{
    public DelimitedParseResult ParseBars(
        MarketDataImportProfile profile,
        InstrumentId instrumentId,
        string sourceFilePath,
        string sourceLabel)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!string.Equals(profile.TargetKind, "bar", StringComparison.Ordinal))
        {
            throw new ArgumentException("Profile targetKind must be bar.", nameof(profile));
        }

        var barType = new BarType(profile.BarType!);
        var lines = ReadAllLines(sourceFilePath, profile.Encoding);
        var issues = new List<CatalogValidationIssue>();
        var bars = new List<Bar>();
        if (lines.Count == 0)
        {
            issues.Add(new("ERR_EMPTY_FILE", "Source file is empty."));
            return new DelimitedParseResult(issues, bars, []);
        }

        var delimiter = UnescapeDelimiter(profile.Delimiter);
        string[]? headers = null;
        var startIndex = 0;
        if (profile.HasHeader)
        {
            headers = SplitLine(lines[0], delimiter);
            startIndex = 1;
        }

        for (var lineIndex = startIndex; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            var sourceLine = lineIndex + 1;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            try
            {
                var fields = SplitLine(line, delimiter);
                var map = BuildFieldMap(headers, fields);
                var startNs = ParseTimestamp(map, profile.Timestamp, sourceLine);
                var endNs = ComputeBarEnd(startNs, barType);
                var bar = new Bar
                {
                    InstrumentId = instrumentId,
                    BarType = barType,
                    StartTimestamp = startNs,
                    EndTimestamp = endNs,
                    Open = ParsePrice(map, profile.Columns.Open!, sourceLine),
                    High = ParsePrice(map, profile.Columns.High!, sourceLine),
                    Low = ParsePrice(map, profile.Columns.Low!, sourceLine),
                    Close = ParsePrice(map, profile.Columns.Close!, sourceLine),
                    Volume = ParseQuantity(map, profile.Columns.Volume!, sourceLine),
                    IsClosed = true,
                    Source = sourceLabel,
                };
                BarInvariants.Validate(bar);
                bars.Add(bar);
            }
            catch (CatalogRowParseException ex)
            {
                issues.Add(new(ex.Code, ex.Message, sourceLine));
            }
        }

        return new DelimitedParseResult(issues, bars, []);
    }

    public DelimitedParseResult ParseTicks(
        MarketDataImportProfile profile,
        InstrumentId instrumentId,
        string sourceFilePath,
        string sourceLabel)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!string.Equals(profile.TargetKind, "tick", StringComparison.Ordinal))
        {
            throw new ArgumentException("Profile targetKind must be tick.", nameof(profile));
        }

        var lines = ReadAllLines(sourceFilePath, profile.Encoding);
        var issues = new List<CatalogValidationIssue>();
        var ticks = new List<TradeTick>();
        if (lines.Count == 0)
        {
            issues.Add(new("ERR_EMPTY_FILE", "Source file is empty."));
            return new DelimitedParseResult(issues, [], ticks);
        }

        var delimiter = UnescapeDelimiter(profile.Delimiter);
        string[]? headers = null;
        var startIndex = 0;
        if (profile.HasHeader)
        {
            headers = SplitLine(lines[0], delimiter);
            startIndex = 1;
        }

        for (var lineIndex = startIndex; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            var sourceLine = lineIndex + 1;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            try
            {
                var fields = SplitLine(line, delimiter);
                var map = BuildFieldMap(headers, fields);
                var eventNs = ParseTimestamp(map, profile.Timestamp, sourceLine);
                var receiveNs = profile.Columns.ReceiveTimestamp is not null
                    && map.TryGetValue(profile.Columns.ReceiveTimestamp, out var receiveRaw)
                    ? ParseRawTimestamp(receiveRaw, profile.Timestamp.Kind, sourceLine)
                    : eventNs;
                ticks.Add(new TradeTick
                {
                    InstrumentId = instrumentId,
                    Price = ParsePrice(map, profile.Columns.Price!, sourceLine),
                    Quantity = ParseQuantity(map, profile.Columns.Quantity!, sourceLine),
                    EventTimestamp = eventNs,
                    ReceiveTimestamp = receiveNs,
                });
            }
            catch (CatalogRowParseException ex)
            {
                issues.Add(new(ex.Code, ex.Message, sourceLine));
            }
        }

        return new DelimitedParseResult(issues, [], ticks);
    }

    private static List<string> ReadAllLines(string path, string? encodingName)
    {
        var encoding = Encoding.UTF8;
        if (!string.IsNullOrWhiteSpace(encodingName))
        {
            encoding = Encoding.GetEncoding(encodingName);
        }

        return File.ReadAllLines(path, encoding).ToList();
    }

    private static string UnescapeDelimiter(string delimiter) =>
        delimiter switch
        {
            "\\t" => "\t",
            "tab" => "\t",
            _ => delimiter,
        };

    private static string[] SplitLine(string line, string delimiter) =>
        line.Split(delimiter, StringSplitOptions.TrimEntries);

    private static Dictionary<string, string> BuildFieldMap(string[]? headers, string[] fields)
    {
        if (headers is null)
        {
            throw new CatalogRowParseException("ERR_NO_HEADER", "hasHeader=false is not supported for profile-driven import.");
        }

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < headers.Length && i < fields.Length; i++)
        {
            map[headers[i]] = fields[i];
        }

        return map;
    }

    private static UtcNanoseconds ParseTimestamp(
        IReadOnlyDictionary<string, string> map,
        TimestampProfile timestamp,
        int sourceLine)
    {
        if (!map.TryGetValue(timestamp.Column, out var raw) || string.IsNullOrWhiteSpace(raw))
        {
            throw new CatalogRowParseException("ERR_MISSING_TIMESTAMP", $"Missing timestamp column '{timestamp.Column}'.");
        }

        return ParseRawTimestamp(raw, timestamp.Kind, sourceLine);
    }

    private static UtcNanoseconds ParseRawTimestamp(string raw, string kind, int sourceLine)
    {
        try
        {
            return kind switch
            {
                "unix_ns" => new UtcNanoseconds(long.Parse(raw, CultureInfo.InvariantCulture)),
                "unix_ms" => new UtcNanoseconds(long.Parse(raw, CultureInfo.InvariantCulture) * 1_000_000L),
                "iso8601" => new UtcNanoseconds(
                    new DateTimeOffset(DateTime.Parse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal))
                        .ToUnixTimeMilliseconds() * 1_000_000L),
                _ => throw new CatalogRowParseException("ERR_TIMESTAMP_KIND", $"Unsupported timestamp kind '{kind}'."),
            };
        }
        catch (CatalogRowParseException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new CatalogRowParseException("ERR_BAD_TIMESTAMP", $"Invalid timestamp value '{raw}': {ex.Message}");
        }
    }

    private static Price ParsePrice(IReadOnlyDictionary<string, string> map, string column, int sourceLine)
    {
        if (!map.TryGetValue(column, out var raw))
        {
            throw new CatalogRowParseException("ERR_MISSING_COLUMN", $"Missing column '{column}'.");
        }

        if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
        {
            throw new CatalogRowParseException("ERR_BAD_DECIMAL", $"Invalid decimal in column '{column}': '{raw}'.");
        }

        return new Price(value);
    }

    private static Quantity ParseQuantity(IReadOnlyDictionary<string, string> map, string column, int sourceLine)
    {
        if (!map.TryGetValue(column, out var raw))
        {
            throw new CatalogRowParseException("ERR_MISSING_COLUMN", $"Missing column '{column}'.");
        }

        if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
        {
            throw new CatalogRowParseException("ERR_BAD_DECIMAL", $"Invalid decimal in column '{column}': '{raw}'.");
        }

        return new Quantity(value);
    }

    private static UtcNanoseconds ComputeBarEnd(UtcNanoseconds start, BarType barType)
    {
        var durationNs = barType.Value switch
        {
            "1m" => 60_000_000_000L,
            "1d" => 86_400_000_000_000L,
            _ => throw new InvalidDataException($"Unsupported bar type for import end computation: {barType.Value}"),
        };
        return new UtcNanoseconds(start.Value + durationNs);
    }

    private sealed class CatalogRowParseException(string code, string message) : Exception(message)
    {
        public string Code { get; } = code;
    }
}

public sealed record DelimitedParseResult(
    IReadOnlyList<CatalogValidationIssue> RowIssues,
    IReadOnlyList<Bar> Bars,
    IReadOnlyList<TradeTick> Ticks)
{
    public int AcceptedRows => Bars.Count + Ticks.Count;

    public int RejectedRows => RowIssues.Count;
}