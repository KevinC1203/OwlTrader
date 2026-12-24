namespace QuantTrading.Charts;

using System.Text.Json;
using System.Text.Json.Serialization;

public sealed class ChartStrategyListDocument
{
    public int Version { get; set; } = 1;

    public string? SelectedEntryId { get; set; }

    public List<ChartStrategyEntry> Entries { get; set; } = [];
}

public sealed class ChartStrategyEntry
{
    public string Id { get; set; } = string.Empty;

    public string? DisplayName { get; set; }

    public string StrategyId { get; set; } = "limit-on-first-trade";

    public Dictionary<string, string> StrategyParameters { get; set; } = new(StringComparer.Ordinal);

    public string InstrumentId { get; set; } = "TX";

    public string BarType { get; set; } = "1m";

    public string Session { get; set; } = "regular";

    public bool LiveTradingEnabled { get; set; }

    public string? AccountId { get; set; }

    public int LotSize { get; set; } = 1;

    public string StartDateTaipei { get; set; } = string.Empty;

    public string EndDateTaipei { get; set; } = string.Empty;

    public string InitialCapital { get; set; } = "1000000";

    public string AccountCurrency { get; set; } = "TWD";

    public string FeeModelConfiguration { get; set; } = "fees=0";

    public string SlippageModelConfiguration { get; set; } = "slippage=0";

    public string FillModelConfiguration { get; set; } = "slippage=1";

    public string DataManifestVersion { get; set; } = "mvp";

    public int? RandomSeed { get; set; }

    public ChartStrategyBacktestSummary? LastBacktest { get; set; }

    public List<ChartTradePointDto>? CachedTradePoints { get; set; }
}

public sealed class ChartStrategyBacktestSummary
{
    public int Orders { get; set; }

    public int Fills { get; set; }

    public decimal RealizedPnL { get; set; }

    public decimal TotalFees { get; set; }

    public string? RanAtUtc { get; set; }

    public IReadOnlyList<string> Warnings { get; set; } = Array.Empty<string>();
}

public static class ChartStrategyDocumentSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static ChartStrategyListDocument Parse(string json) =>
        JsonSerializer.Deserialize<ChartStrategyListDocument>(json, Options)
        ?? new ChartStrategyListDocument();

    public static string Serialize(ChartStrategyListDocument document) =>
        JsonSerializer.Serialize(document, Options);
}