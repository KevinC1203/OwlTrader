namespace QuantTrading.Backtest;

/// <summary>REQ-005 bar-based fill assumptions (draft defaults for MVP).</summary>
public sealed record BacktestFillOptions
{
    public decimal SlippagePoints { get; init; }

    public static BacktestFillOptions FromRequest(string? fillModelConfiguration)
    {
        if (string.IsNullOrWhiteSpace(fillModelConfiguration))
        {
            return new BacktestFillOptions { SlippagePoints = 0 };
        }

        const string prefix = "slippage=";
        if (fillModelConfiguration.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && decimal.TryParse(fillModelConfiguration[prefix.Length..], out var slippage))
        {
            return new BacktestFillOptions { SlippagePoints = slippage };
        }

        return new BacktestFillOptions { SlippagePoints = 0 };
    }
}