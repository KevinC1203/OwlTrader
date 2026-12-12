namespace QuantTrading.Persistence;

using QuantTrading.Abstractions;

public sealed class StartupReconciliationService : IReconciliationService
{
    public Task<ReconciliationResult> ReconcileStartupAsync(
        ReconciliationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var byClient = request.VenueOrders
            .GroupBy(o => o.ClientOrderId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);

        foreach (var journalOrder in request.JournalOrders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!byClient.TryGetValue(journalOrder.ClientOrderId, out var venue))
            {
                if (journalOrder.LeavesQuantity > 0)
                {
                    return Task.FromResult(ReconciliationResult.Failed(
                        $"Open journal order '{journalOrder.ClientOrderId}' missing from venue snapshot."));
                }

                continue;
            }

            if (!string.Equals(venue.Status, journalOrder.Status, StringComparison.Ordinal))
            {
                return Task.FromResult(ReconciliationResult.Failed(
                    $"Status mismatch for '{journalOrder.ClientOrderId}': journal={journalOrder.Status}, venue={venue.Status}."));
            }

            if (venue.LeavesQuantity != journalOrder.LeavesQuantity)
            {
                return Task.FromResult(ReconciliationResult.Failed(
                    $"LeavesQty mismatch for '{journalOrder.ClientOrderId}'."));
            }
        }

        return Task.FromResult(ReconciliationResult.Success());
    }
}