namespace QuantTrading.Backtest.BarHistorical;

using QuantTrading.Domain;

public static class MultiSourceBarMerger
{
    public static IReadOnlyList<Bar> Merge(
        IReadOnlyList<IReadOnlyList<Bar>> sourcesByPriority,
        SymbolDataMergeMode mergeMode,
        string canonicalInstrumentId)
    {
        if (sourcesByPriority.Count == 0)
        {
            return [];
        }

        if (sourcesByPriority.Count == 1)
        {
            return Relabel(sourcesByPriority[0], canonicalInstrumentId);
        }

        return mergeMode switch
        {
            SymbolDataMergeMode.PrimaryWithFallback => Relabel(
                MergePrimaryWithFallback(sourcesByPriority),
                canonicalInstrumentId),
            _ => Relabel(MergeByPriority(sourcesByPriority), canonicalInstrumentId),
        };
    }

    private static List<Bar> MergeByPriority(IReadOnlyList<IReadOnlyList<Bar>> sourcesByPriority)
    {
        var byTimestamp = new SortedDictionary<long, Bar>();
        foreach (var source in sourcesByPriority)
        {
            foreach (var bar in source)
            {
                var key = bar.EndTimestamp.Value;
                byTimestamp.TryAdd(key, bar);
            }
        }

        return byTimestamp.Values.ToList();
    }

    private static List<Bar> MergePrimaryWithFallback(IReadOnlyList<IReadOnlyList<Bar>> sourcesByPriority)
    {
        if (sourcesByPriority.Count == 0)
        {
            return [];
        }

        if (sourcesByPriority.Count == 1)
        {
            return sourcesByPriority[0].ToList();
        }

        var byTimestamp = new SortedDictionary<long, Bar>();
        foreach (var bar in sourcesByPriority[0])
        {
            byTimestamp[bar.EndTimestamp.Value] = bar;
        }

        foreach (var fallback in sourcesByPriority.Skip(1))
        {
            foreach (var bar in fallback)
            {
                byTimestamp.TryAdd(bar.EndTimestamp.Value, bar);
            }
        }

        return byTimestamp.Values.ToList();
    }

    private static IReadOnlyList<Bar> Relabel(IReadOnlyList<Bar> bars, string instrumentId)
    {
        if (bars.Count == 0)
        {
            return bars;
        }

        var id = new InstrumentId(instrumentId);
        return bars
            .Select(b => b with { InstrumentId = id })
            .ToList();
    }
}