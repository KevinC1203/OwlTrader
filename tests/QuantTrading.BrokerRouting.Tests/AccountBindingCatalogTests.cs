namespace QuantTrading.BrokerRouting.Tests;

using QuantTrading.BrokerRouting;
using QuantTrading.Domain;

public sealed class AccountBindingCatalogTests
{
    [Fact]
    public void REQ011_ReplaceBindingsForClient_RemovesStaleBindingsAndKeepsOtherClients()
    {
        var fubon1 = new BrokerClientId("fubon-1");
        var paper1 = new BrokerClientId("paper-1");
        var catalog = new AccountBindingCatalog(
        [
            CreateBinding("fubon-1-stale-a", fubon1),
            CreateBinding("fubon-1-stale-b", fubon1),
            CreateBinding("paper-1-keep", paper1),
        ],
        [
            CreateCapabilities(fubon1, "fubon-neo"),
            CreateCapabilities(paper1, "example"),
        ]);

        var fresh = CreateBinding("fubon-1-fresh", fubon1);
        catalog.ReplaceBindingsForClient(fubon1, [fresh]);

        Assert.False(catalog.TryResolve(new AccountId("fubon-1-stale-a"), out _));
        Assert.False(catalog.TryResolve(new AccountId("fubon-1-stale-b"), out _));
        Assert.True(catalog.TryResolve(new AccountId("fubon-1-fresh"), out var resolvedFresh));
        Assert.Equal(fresh, resolvedFresh);
        Assert.True(catalog.TryResolve(new AccountId("paper-1-keep"), out var resolvedPaper));
        Assert.Equal(paper1, resolvedPaper.ExecutionClientId);
        Assert.Equal(2, catalog.List().Count);
    }

    [Fact]
    public void REQ011_ReplaceBindingsForClient_EmptyReplacement_ClearsOnlyTargetClient()
    {
        var fubon1 = new BrokerClientId("fubon-1");
        var fubon2 = new BrokerClientId("fubon-2");
        var catalog = new AccountBindingCatalog(
        [
            CreateBinding("fubon-1-acct", fubon1),
            CreateBinding("fubon-2-acct", fubon2),
        ],
        [
            CreateCapabilities(fubon1, "fubon-neo"),
            CreateCapabilities(fubon2, "fubon-neo"),
        ]);

        catalog.ReplaceBindingsForClient(fubon1, []);

        Assert.False(catalog.TryResolve(new AccountId("fubon-1-acct"), out _));
        Assert.True(catalog.TryResolve(new AccountId("fubon-2-acct"), out _));
        Assert.Single(catalog.List());
    }

    private static TradingAccountBinding CreateBinding(string accountId, BrokerClientId clientId) =>
        new()
        {
            AccountId = new AccountId(accountId),
            DisplayName = accountId,
            ExecutionClientId = clientId,
            DataClientId = clientId,
        };

    private static BrokerCapabilityDeclaration CreateCapabilities(BrokerClientId clientId, string adapter) =>
        new()
        {
            ClientId = clientId,
            Adapter = adapter,
            Venue = "TAIFEX",
            SupportsMarginQuery = true,
            SupportsSequenceGapDetection = false,
            FilledHistoryMaxDays = 7,
            ReportedOrderRatePerSecond = 100,
            ReportedAccountQueryRatePerSecond = 100,
        };
}
