namespace QuantTrading.Charts;

using System.Globalization;
using System.Security.Cryptography;
using System.Text;

public static class ChartStrategyLiveExecutionFingerprint
{
    public static bool OnlySelectionChanged(ChartStrategyListDocument previous, ChartStrategyListDocument incoming)
    {
        if (previous.Version != incoming.Version)
        {
            return false;
        }

        if (previous.Entries.Count != incoming.Entries.Count)
        {
            return false;
        }

        foreach (var next in incoming.Entries)
        {
            var prev = previous.Entries.FirstOrDefault(e => string.Equals(e.Id, next.Id, StringComparison.Ordinal));
            if (prev is null || !string.Equals(Compute(prev), Compute(next), StringComparison.Ordinal))
            {
                return false;
            }
        }

        return !string.Equals(previous.SelectedEntryId, incoming.SelectedEntryId, StringComparison.Ordinal);
    }

    public static string Compute(ChartStrategyEntry entry)
    {
        var refs = entry.ReferenceSeries ?? [];
        var sb = new StringBuilder();
        sb.Append(entry.StrategyId).Append('|');
        sb.Append(entry.InstrumentId).Append('|');
        sb.Append(entry.BarType).Append('|');
        sb.Append(entry.Session).Append('|');
        sb.Append(entry.AccountId).Append('|');
        sb.Append(entry.ExecutionInstrumentId).Append('|');
        sb.Append(entry.QuantityMultiplier.ToString(CultureInfo.InvariantCulture)).Append('|');
        sb.Append(entry.VirtualPositionManagementEnabled).Append('|');
        sb.Append(entry.ExecutionMode).Append('|');
        sb.Append(entry.ContinuousRolloverEnabled).Append('|');
        sb.Append(entry.RolloverDaysBeforeSettlement).Append('|');
        foreach (var pair in entry.StrategyParameters.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            sb.Append(pair.Key).Append('=').Append(pair.Value).Append(';');
        }

        foreach (var r in refs.OrderBy(r => r.InstrumentId, StringComparer.Ordinal))
        {
            sb.Append(r.InstrumentId).Append(':').Append(r.BarType).Append(':').Append(r.Session).Append(';');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}