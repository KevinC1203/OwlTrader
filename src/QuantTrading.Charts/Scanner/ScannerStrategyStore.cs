namespace QuantTrading.Charts.Scanner;

using System.Text.Json;
using QuantTrading.Charts.Settings;

/// <summary>
/// Persists multi-symbol scanner strategy entries atomically to <c>scanner-strategies.json</c> (ADR-006).
/// </summary>
public sealed class ScannerStrategyStore
{
    public const string DefaultFileName = "scanner-strategies.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly string _filePath;
    private readonly object _gate = new();

    public ScannerStrategyStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = Path.GetFullPath(filePath);
    }

    public string FilePath => _filePath;

    public static ScannerStrategyStore ForDirectory(string configDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configDirectory);
        return new ScannerStrategyStore(Path.Combine(configDirectory, DefaultFileName));
    }

    public ScannerStrategyDocument Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_filePath))
            {
                return new ScannerStrategyDocument();
            }

            var json = File.ReadAllText(_filePath);
            if (string.IsNullOrWhiteSpace(json))
            {
                return new ScannerStrategyDocument();
            }

            var parsed = JsonSerializer.Deserialize<ScannerStrategyDocument>(json, JsonOptions);
            return Normalize(parsed ?? new ScannerStrategyDocument());
        }
    }

    public void Save(ScannerStrategyDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        lock (_gate)
        {
            var normalized = Normalize(document);
            var json = JsonSerializer.Serialize(normalized, JsonOptions);
            AtomicFileWriter.WriteAllText(_filePath, json);
        }
    }

    private static ScannerStrategyDocument Normalize(ScannerStrategyDocument source)
    {
        var entries = new List<ScannerStrategyEntry>(source.Entries?.Count ?? 0);
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (source.Entries is not null)
        {
            foreach (var raw in source.Entries)
            {
                if (raw is null)
                {
                    continue;
                }

                var id = string.IsNullOrWhiteSpace(raw.Id)
                    ? Guid.NewGuid().ToString("N")
                    : raw.Id.Trim();
                if (!seenIds.Add(id))
                {
                    continue;
                }

                var mode = string.Equals(raw.ExecutionMode?.Trim(), "live", StringComparison.OrdinalIgnoreCase)
                    ? "live"
                    : "sim";
                var filter = raw.UniverseFilter ?? new ScannerUniverseFilterDto();
                var risk = raw.RiskLimits ?? new ScannerRiskLimitsDto();

                entries.Add(new ScannerStrategyEntry
                {
                    Id = id,
                    DisplayName = string.IsNullOrWhiteSpace(raw.DisplayName) ? null : raw.DisplayName.Trim(),
                    StrategyId = string.IsNullOrWhiteSpace(raw.StrategyId)
                        ? "calendar-spread-scanner"
                        : raw.StrategyId.Trim(),
                    StrategyKind = string.IsNullOrWhiteSpace(raw.StrategyKind)
                        ? "MultiSymbolScanner"
                        : raw.StrategyKind.Trim(),
                    ExecutionMode = mode,
                    AccountId = string.IsNullOrWhiteSpace(raw.AccountId) ? null : raw.AccountId.Trim(),
                    Enabled = raw.Enabled,
                    UniverseSource = string.IsNullOrWhiteSpace(raw.UniverseSource)
                        ? "taifex-all-calendar-spreads"
                        : raw.UniverseSource.Trim(),
                    UniverseFilter = new ScannerUniverseFilterDto
                    {
                        ProductPrefixes = filter.ProductPrefixes is null
                            ? []
                            : filter.ProductPrefixes
                                .Where(p => !string.IsNullOrWhiteSpace(p))
                                .Select(p => p.Trim().ToUpperInvariant())
                                .Distinct(StringComparer.OrdinalIgnoreCase)
                                .ToList(),
                        ExplicitSymbols = filter.ExplicitSymbols is null
                            ? []
                            : filter.ExplicitSymbols
                                .Where(s => !string.IsNullOrWhiteSpace(s))
                                .Select(s => s.Trim())
                                .Distinct(StringComparer.OrdinalIgnoreCase)
                                .ToList(),
                        MinNearExpiry = string.IsNullOrWhiteSpace(filter.MinNearExpiry) ? null : filter.MinNearExpiry.Trim(),
                        MaxFarExpiry = string.IsNullOrWhiteSpace(filter.MaxFarExpiry) ? null : filter.MaxFarExpiry.Trim(),
                        SpreadsOnly = filter.SpreadsOnly,
                    },
                    SubscribeBooks = raw.SubscribeBooks,
                    SubscribeTrades = raw.SubscribeTrades,
                    TimerIntervalMs = raw.TimerIntervalMs <= 0 ? 1000 : raw.TimerIntervalMs,
                    PointValueTwd = raw.PointValueTwd > 0m ? raw.PointValueTwd : 200m,
                    FeePerLotTwd = raw.FeePerLotTwd >= 0m ? raw.FeePerLotTwd : 50m,
                    StrategyParameters = raw.StrategyParameters is null
                        ? new Dictionary<string, string>(StringComparer.Ordinal)
                        : new Dictionary<string, string>(raw.StrategyParameters, StringComparer.Ordinal),
                    RiskLimits = new ScannerRiskLimitsDto
                    {
                        MaxWorkingOrders = risk.MaxWorkingOrders < 0 ? 0 : risk.MaxWorkingOrders,
                        MaxTotalOpenLots = risk.MaxTotalOpenLots < 0 ? 0 : risk.MaxTotalOpenLots,
                        MaxOrdersPerSecond = risk.MaxOrdersPerSecond < 0 ? 0 : risk.MaxOrdersPerSecond,
                        MaxDailyLossTwd = risk.MaxDailyLossTwd < 0m ? 0m : risk.MaxDailyLossTwd,
                    },
                    CustomState = raw.CustomState is null
                        ? new Dictionary<string, string>(StringComparer.Ordinal)
                        : new Dictionary<string, string>(raw.CustomState, StringComparer.Ordinal),
                });
            }
        }

        var selectedId = string.IsNullOrWhiteSpace(source.SelectedEntryId)
            ? null
            : source.SelectedEntryId.Trim();
        if (selectedId is not null && !seenIds.Contains(selectedId))
        {
            selectedId = entries.Count > 0 ? entries[0].Id : null;
        }

        return new ScannerStrategyDocument
        {
            Version = source.Version <= 0 ? 1 : source.Version,
            SelectedEntryId = selectedId,
            Entries = entries,
        };
    }
}
