using QuantTrading.Abstractions;
using QuantTrading.Persistence;

namespace QuantTrading.Persistence.Tests;

public sealed class StartupReconciliationServiceTests
{
    [Fact]
    public async Task ADR008_MismatchFailsClosed()
    {
        var service = new StartupReconciliationService();
        var request = new ReconciliationRequest
        {
            MaxQueryWindowDays = 2,
            JournalOrders =
            [
                new JournalOrderState { ClientOrderId = "a", Status = "Accepted", LeavesQuantity = 1 },
            ],
            VenueOrders =
            [
                new VenueOrderSnapshot { ClientOrderId = "a", Status = "Canceled", LeavesQuantity = 0 },
            ],
        };

        var result = await service.ReconcileStartupAsync(request, CancellationToken.None);

        Assert.False(result.Passed);
        Assert.True(result.FailClosed);
    }

    [Fact]
    public async Task ADR008_MatchingSnapshotPasses()
    {
        var service = new StartupReconciliationService();
        var request = new ReconciliationRequest
        {
            MaxQueryWindowDays = 2,
            JournalOrders =
            [
                new JournalOrderState { ClientOrderId = "a", Status = "Accepted", LeavesQuantity = 1 },
            ],
            VenueOrders =
            [
                new VenueOrderSnapshot { ClientOrderId = "a", Status = "Accepted", LeavesQuantity = 1 },
            ],
        };

        var result = await service.ReconcileStartupAsync(request, CancellationToken.None);

        Assert.True(result.Passed);
        Assert.False(result.FailClosed);
    }
}