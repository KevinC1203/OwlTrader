namespace QuantTrading.Backtest.Optimization;

using System.Globalization;

public static class ParameterGrid
{
    public static long CountCombinationRows(IReadOnlyList<OptimizationParameterRangeSpec> ranges, bool onlyEnabled = true)
    {
        long product = 1;
        foreach (var range in ranges)
        {
            if (onlyEnabled && !range.Enabled)
            {
                continue;
            }

            var count = CountValuesForRange(range);
            if (count <= 0)
            {
                return 0;
            }

            product *= count;
            if (product > long.MaxValue / 2)
            {
                return long.MaxValue;
            }
        }

        return product == 1 && ranges.All(r => !r.Enabled) ? 1 : Math.Max(1, product);
    }

    public static int CountValuesForRange(OptimizationParameterRangeSpec range)
    {
        if (!range.Enabled)
        {
            return 1;
        }

        if (TryAsIntGrid(range, out var intValues))
        {
            return intValues.Count;
        }

        if (TryAsDecimalGrid(range, out var decValues))
        {
            return decValues.Count;
        }

        return 1;
    }

    public static IEnumerable<IReadOnlyDictionary<string, string>> EnumerateExhaustive(
        IReadOnlyList<OptimizationParameterRangeSpec> ranges,
        IReadOnlyDictionary<string, string> fixedValues)
    {
        var axes = BuildAxes(ranges);
        if (axes.Count == 0)
        {
            yield return new Dictionary<string, string>(fixedValues, StringComparer.Ordinal);
            yield break;
        }

        var indices = new int[axes.Count];
        while (true)
        {
            var combo = new Dictionary<string, string>(fixedValues, StringComparer.Ordinal);
            for (var i = 0; i < axes.Count; i++)
            {
                combo[axes[i].Name] = axes[i].Values[indices[i]];
            }

            yield return combo;

            var carry = axes.Count - 1;
            while (carry >= 0)
            {
                indices[carry]++;
                if (indices[carry] < axes[carry].Values.Count)
                {
                    break;
                }

                indices[carry] = 0;
                carry--;
            }

            if (carry < 0)
            {
                yield break;
            }
        }
    }

    public static IReadOnlyList<string> GetAxisValues(OptimizationParameterRangeSpec range)
    {
        if (!range.Enabled)
        {
            return [];
        }

        if (TryAsIntGrid(range, out var ints))
        {
            return ints.Select(static v => v.ToString(CultureInfo.InvariantCulture)).ToList();
        }

        if (TryAsDecimalGrid(range, out var decs))
        {
            return decs.Select(static v => v.ToString(CultureInfo.InvariantCulture)).ToList();
        }

        return [range.Start];
    }

    private static List<ParameterAxis> BuildAxes(IReadOnlyList<OptimizationParameterRangeSpec> ranges)
    {
        var axes = new List<ParameterAxis>();
        foreach (var range in ranges)
        {
            if (!range.Enabled)
            {
                continue;
            }

            var values = GetAxisValues(range);
            if (values.Count == 0)
            {
                continue;
            }

            axes.Add(new ParameterAxis(range.Name, values));
        }

        return axes;
    }

    private static bool TryAsIntGrid(OptimizationParameterRangeSpec range, out List<int> values)
    {
        values = [];
        if (!int.TryParse(range.Start, NumberStyles.Integer, CultureInfo.InvariantCulture, out var start)
            || !int.TryParse(range.End, NumberStyles.Integer, CultureInfo.InvariantCulture, out var end)
            || !int.TryParse(range.Step, NumberStyles.Integer, CultureInfo.InvariantCulture, out var step)
            || step <= 0)
        {
            return false;
        }

        if (start > end)
        {
            (start, end) = (end, start);
        }

        for (var v = start; v <= end; v += step)
        {
            values.Add(v);
        }

        return values.Count > 0;
    }

    private static bool TryAsDecimalGrid(OptimizationParameterRangeSpec range, out List<decimal> values)
    {
        values = [];
        if (!decimal.TryParse(range.Start, NumberStyles.Float, CultureInfo.InvariantCulture, out var start)
            || !decimal.TryParse(range.End, NumberStyles.Float, CultureInfo.InvariantCulture, out var end)
            || !decimal.TryParse(range.Step, NumberStyles.Float, CultureInfo.InvariantCulture, out var step)
            || step <= 0m)
        {
            return false;
        }

        if (start > end)
        {
            (start, end) = (end, start);
        }

        for (var v = start; v <= end + step / 2m; v += step)
        {
            values.Add(decimal.Round(v, 10));
            if (values.Count > 100_000)
            {
                break;
            }
        }

        return values.Count > 0;
    }

    private sealed record ParameterAxis(string Name, IReadOnlyList<string> Values);
}