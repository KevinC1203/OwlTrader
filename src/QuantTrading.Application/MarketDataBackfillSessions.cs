namespace QuantTrading.Application;

public static class MarketDataBackfillSessions
{
    public static bool IsAllSessions(string? session) =>
        string.Equals(session, "both", StringComparison.OrdinalIgnoreCase)
        || string.Equals(session, "all", StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<string> ResolveFubonStorageSessions(string? session)
    {
        if (IsAllSessions(session))
        {
            return ["regular", "afterhours"];
        }

        if (string.Equals(session, "afterhours", StringComparison.OrdinalIgnoreCase))
        {
            return ["afterhours"];
        }

        if (string.Equals(session, "regular", StringComparison.OrdinalIgnoreCase))
        {
            return ["regular"];
        }

        throw new InvalidOperationException("Session must be regular, afterhours, both, or all.");
    }

    public static BackfillRequest WithSession(BackfillRequest request, string session) =>
        new()
        {
            InstrumentId = request.InstrumentId,
            Kind = request.Kind,
            FromTaipei = request.FromTaipei,
            ToTaipei = request.ToTaipei,
            Session = session,
        };
}

public sealed record SessionBackfillOutcome(string Session, BackfillStatus Status);

public sealed record MultiSessionBackfillResult(
    string State,
    int TotalRowsWritten,
    int ApiCalls,
    int RateLimitWaits,
    string? Error,
    IReadOnlyList<SessionBackfillOutcome> Sessions)
{
    public static MultiSessionBackfillResult FromOutcomes(IReadOnlyList<SessionBackfillOutcome> outcomes)
    {
        var totalRows = outcomes.Sum(o => o.Status.RowsWritten);
        var apiCalls = outcomes.Max(o => o.Status.ApiCalls);
        var rateLimitWaits = outcomes.Max(o => o.Status.RateLimitWaits);
        var errors = outcomes
            .Where(o => !string.Equals(o.Status.State, "completed", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(o.Status.Error))
            .Select(o => $"{o.Session}: {o.Status.Error}")
            .ToList();

        var allCompleted = outcomes.All(o =>
            string.Equals(o.Status.State, "completed", StringComparison.OrdinalIgnoreCase));
        var anyCompleted = outcomes.Any(o =>
            string.Equals(o.Status.State, "completed", StringComparison.OrdinalIgnoreCase));

        var state = allCompleted
            ? "completed"
            : anyCompleted
                ? "partial"
                : "failed";

        return new MultiSessionBackfillResult(
            state,
            totalRows,
            apiCalls,
            rateLimitWaits,
            errors.Count > 0 ? string.Join("; ", errors) : null,
            outcomes);
    }
}