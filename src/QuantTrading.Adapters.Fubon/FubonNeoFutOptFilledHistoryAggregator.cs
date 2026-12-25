namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Abstractions;
using QuantTrading.Abstractions.RuntimeLogging;
using QuantTrading.Domain;

/// <summary>Merges Fubon FutOpt <c>FilledHistory</c> across day/night futures and options market types.</summary>
public static class FubonNeoFutOptFilledHistoryAggregator
{
    private static readonly FutOptMarketType[] MarketTypes =
    [
        FutOptMarketType.Future,
        FutOptMarketType.FutureNight,
        FutOptMarketType.Option,
        FutOptMarketType.OptionNight,
    ];

    public readonly record struct FilledHistoryAttempt(
        bool IsSuccess,
        string? Message,
        IReadOnlyList<FutOptFilledData>? Data);

    public static IReadOnlyList<Fill> Query(
        Func<FutOptMarketType, FilledHistoryAttempt> queryMarket,
        AccountId accountId,
        string start,
        string end,
        IInstrumentSpecificationSource? specifications,
        IRuntimeLogSink? logs,
        Func<UtcNanoseconds> clock)
    {
        ArgumentNullException.ThrowIfNull(queryMarket);
        ArgumentNullException.ThrowIfNull(clock);

        var successes = 0;
        var failures = new List<(FutOptMarketType MarketType, string Error)>();
        var dedup = new Dictionary<string, Fill>(StringComparer.Ordinal);

        foreach (var marketType in MarketTypes)
        {
            FilledHistoryAttempt attempt;
            try
            {
                attempt = queryMarket(marketType);
            }
            catch (Exception ex)
            {
                failures.Add((marketType, ex.Message));
                continue;
            }

            if (!attempt.IsSuccess)
            {
                failures.Add((marketType, attempt.Message ?? "Broker FilledHistory returned failure."));
                continue;
            }

            successes++;
            if (attempt.Data is null || attempt.Data.Count == 0)
            {
                continue;
            }

            foreach (var row in attempt.Data)
            {
                var fill = FubonNeoFillCodec.ToDomainFill(row, accountId, clock, specifications);
                dedup[fill.FillId.Value] = fill;
            }
        }

        var allFailed = successes == 0 && failures.Count == MarketTypes.Length;
        var failureLevel = allFailed ? RuntimeLogLevel.Error : RuntimeLogLevel.Warn;
        foreach (var (marketType, error) in failures)
        {
            logs?.LogApi(
                failureLevel,
                nameof(FubonNeoBrokerQueries),
                $"FilledHistory failed for {marketType}",
                new
                {
                    marketType = marketType.ToString(),
                    start,
                    end,
                    error,
                });
        }

        if (allFailed)
        {
            var marketList = string.Join(", ", failures.Select(f => f.MarketType));
            var details = string.Join("; ", failures.Select(f => $"{f.MarketType}: {f.Error}"));
            throw new InvalidOperationException(
                $"FilledHistory failed for all queried market types ({marketList}) [{start}..{end}]: {details}");
        }

        return dedup.Values.ToList();
    }
}