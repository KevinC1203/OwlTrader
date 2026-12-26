namespace QuantTrading.TradingCalendar;

using System.Globalization;
using System.Text;
using QuantTrading.Domain;

/// <summary>Deterministic MultiCharts-style Custom Futures parameter line (read-only, copyable).</summary>
public static class CustomFuturesSymbolCodeEncoder
{
    public static string Encode(SymbolDefinition symbol)
    {
        if (!symbol.IsContinuous || symbol.ContinuousConfig is null)
        {
            return string.Empty;
        }

        var cfg = symbol.ContinuousConfig;
        var root = symbol.SymbolRoot ?? cfg.RootSymbol;
        var source = symbol.StorageSourceId ?? "custom";
        var sb = new StringBuilder();
        sb.Append("CF|src=").Append(source.ToLowerInvariant());
        sb.Append("|ex=").Append(symbol.Exchange.ToUpperInvariant());
        sb.Append("|root=").Append(root.ToUpperInvariant());
        sb.Append("|name=").Append(symbol.Symbol.ToUpperInvariant());
        sb.Append("|rank=").Append(cfg.ContractRankNearest.ToString(CultureInfo.InvariantCulture));
        sb.Append("|months=");
        var letters = cfg.ContractMonthLetters.Count > 0
            ? string.Join(',', cfg.ContractMonthLetters.Select(l => l.Trim().ToUpperInvariant()))
            : string.Join(',', CustomFuturesContractMonths.ResolveMonthNumbers(cfg));
        sb.Append(letters);
        sb.Append("|adj=").Append(FormatAdjustment(cfg.BackAdjustmentMode));
        sb.Append("|roll=").Append(cfg.RolloverMode.ToString());
        switch (cfg.RolloverMode)
        {
            case CustomFuturesRolloverMode.Time:
                sb.Append('|').Append(cfg.TradingDaysPriorToExpiration.ToString(CultureInfo.InvariantCulture));
                sb.Append("TD|").Append(cfg.OffsetMonthsPrior.ToString(CultureInfo.InvariantCulture)).Append("MO");
                break;
            case CustomFuturesRolloverMode.Event:
                sb.Append('|').Append(cfg.DaysOfHigher.ToString(CultureInfo.InvariantCulture)).Append("DH|");
                sb.Append(cfg.EventMetric.ToString());
                break;
            case CustomFuturesRolloverMode.Legacy:
                sb.Append('|').Append(cfg.RolloverRuleType.ToString());
                if (cfg.DaysBeforeExpiry is { } dbe)
                {
                    sb.Append('|').Append(dbe.TradingDaysBeforeExpiry.ToString(CultureInfo.InvariantCulture)).Append("TD");
                }

                break;
        }

        return sb.ToString();
    }

    private static string FormatAdjustment(ContinuousBackAdjustmentMode mode) =>
        mode switch
        {
            ContinuousBackAdjustmentMode.Difference => "AbsoluteDifference",
            ContinuousBackAdjustmentMode.Ratio => "Ratio",
            _ => "None",
        };
}