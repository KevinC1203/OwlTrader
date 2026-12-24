namespace QuantTrading.Backtest.Optimization;

using QuantTrading.Domain;

public static class GeneticBarModeOptimizer
{
    public static IReadOnlyList<(IReadOnlyDictionary<string, string> Parameters, BarModePerformanceMetrics Metrics)> Optimize(
        BarModeOptimizationRequest request,
        BarModeOptimizationRunner runner,
        IReadOnlyDictionary<string, string> baselineParameters) =>
        OptimizeOnSeries(request, runner, baselineParameters, null);

    public static IReadOnlyList<(IReadOnlyDictionary<string, string> Parameters, BarModePerformanceMetrics Metrics)> OptimizeOnSeries(
        BarModeOptimizationRequest request,
        BarModeOptimizationRunner runner,
        IReadOnlyDictionary<string, string> baselineParameters,
        IReadOnlyList<IReadOnlyList<Bar>>? seriesOverride)
    {
        var ga = request.Genetic;
        var random = ga.Seed.HasValue ? new Random(ga.Seed.Value) : Random.Shared;
        var axes = request.ParameterRanges
            .Where(static r => r.Enabled)
            .Select(static r => (r.Name, Values: ParameterGrid.GetAxisValues(r)))
            .Where(static a => a.Values.Count > 0)
            .ToList();

        if (axes.Count == 0)
        {
            var metrics = runner.Evaluate(baselineParameters, seriesOverride);
            return [(baselineParameters, metrics)];
        }

        List<Dictionary<string, string>> CreatePopulation()
        {
            var population = new List<Dictionary<string, string>>();
            for (var i = 0; i < ga.PopulationSize; i++)
            {
                population.Add(SampleChromosome(random, baselineParameters, axes));
            }

            return population;
        }

        var population = CreatePopulation();
        var results = new List<(IReadOnlyDictionary<string, string>, BarModePerformanceMetrics)>();

        for (var gen = 0; gen < ga.Generations; gen++)
        {
            var scored = population
                .Select(p =>
                {
                    var metrics = runner.Evaluate(p, seriesOverride);
                    var score = BarModePerformanceAnalyzer.ObjectiveScore(metrics, request.Objective);
                    if (metrics.TradeCount < request.MinTrades)
                    {
                        score = double.NegativeInfinity;
                    }

                    return (Chromosome: p, Metrics: metrics, Score: score);
                })
                .OrderByDescending(static s => s.Score)
                .ThenByDescending(static s => s.Metrics.NetProfit)
                .ToList();

            foreach (var row in scored)
            {
                results.Add((row.Chromosome, row.Metrics));
            }

            var next = new List<Dictionary<string, string>>();
            for (var e = 0; e < Math.Min(ga.ElitismCount, scored.Count); e++)
            {
                next.Add(new Dictionary<string, string>(scored[e].Chromosome, StringComparer.Ordinal));
            }

            while (next.Count < ga.PopulationSize)
            {
                var parentA = TournamentSelect(scored, random);
                var parentB = TournamentSelect(scored, random);
                var child = Crossover(parentA.Chromosome, parentB.Chromosome, axes, random, ga.CrossoverRate);
                Mutate(child, axes, random, ga.MutationRate);
                next.Add(child);
            }

            population = next;
        }

        return results;
    }

    private static Dictionary<string, string> SampleChromosome(
        Random random,
        IReadOnlyDictionary<string, string> baseline,
        IReadOnlyList<(string Name, IReadOnlyList<string> Values)> axes)
    {
        var chromosome = new Dictionary<string, string>(baseline, StringComparer.Ordinal);
        foreach (var (name, values) in axes)
        {
            chromosome[name] = values[random.Next(values.Count)];
        }

        return chromosome;
    }

    private static (Dictionary<string, string> Chromosome, BarModePerformanceMetrics Metrics, double Score) TournamentSelect(
        List<(Dictionary<string, string> Chromosome, BarModePerformanceMetrics Metrics, double Score)> scored,
        Random random)
    {
        const int k = 3;
        (Dictionary<string, string> Chromosome, BarModePerformanceMetrics Metrics, double Score) best = scored[0];
        for (var i = 0; i < k; i++)
        {
            var pick = scored[random.Next(scored.Count)];
            if (pick.Score > best.Score)
            {
                best = pick;
            }
        }

        return best;
    }

    private static Dictionary<string, string> Crossover(
        Dictionary<string, string> a,
        Dictionary<string, string> b,
        IReadOnlyList<(string Name, IReadOnlyList<string> Values)> axes,
        Random random,
        double crossoverRate)
    {
        var child = new Dictionary<string, string>(a, StringComparer.Ordinal);
        if (random.NextDouble() > crossoverRate)
        {
            return child;
        }

        foreach (var (name, _) in axes)
        {
            if (random.NextDouble() < 0.5 && b.TryGetValue(name, out var value))
            {
                child[name] = value;
            }
        }

        return child;
    }

    private static void Mutate(
        Dictionary<string, string> child,
        IReadOnlyList<(string Name, IReadOnlyList<string> Values)> axes,
        Random random,
        double mutationRate)
    {
        foreach (var (name, values) in axes)
        {
            if (random.NextDouble() < mutationRate)
            {
                child[name] = values[random.Next(values.Count)];
            }
        }
    }
}