namespace QuantTrading.TradingCalendar;

public sealed class CustomFuturesStitchDiagnostics
{
    public IReadOnlyList<string> MissingUnderlyingContracts { get; init; } = [];

    public IReadOnlyList<string> UsedUnderlyingContracts { get; init; } = [];

    public string? WarningMessage { get; init; }

    public static CustomFuturesStitchDiagnostics Build(
        IReadOnlyList<string> missing,
        IReadOnlyList<string> used)
    {
        string? warning = null;
        if (used.Count == 0)
        {
            warning = "No underlying contracts with market data were found for this Custom Futures definition.";
        }
        else if (missing.Count > 0)
        {
            warning = $"Missing underlying contracts (stitched {used.Count} available): {string.Join(", ", missing)}";
        }

        return new CustomFuturesStitchDiagnostics
        {
            MissingUnderlyingContracts = missing,
            UsedUnderlyingContracts = used,
            WarningMessage = warning,
        };
    }
}