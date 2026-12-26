namespace QuantTrading.Application;

public sealed class MarketDataManualImportRequest
{
    public string? SourceId { get; init; }

    public string? SymbolCode { get; init; }

    public string? FilePath { get; init; }

    public string? ProfileId { get; init; }

    /// <summary>Bar storage resolution when importing bars (e.g. 1m, 1d). Defaults to 1m.</summary>
    public string? Resolution { get; init; }

    /// <summary>When true, treat the file as ticks instead of bars (CSV profile targetKind=tick only).</summary>
    public bool ImportTicks { get; init; }
}