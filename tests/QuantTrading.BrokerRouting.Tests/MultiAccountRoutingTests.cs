namespace QuantTrading.BrokerRouting.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Adapters.Example;
using QuantTrading.BrokerRouting;
using QuantTrading.Core.Clock;
using QuantTrading.Core.Kernel;
using QuantTrading.Domain;
using QuantTrading.Risk;

public sealed class MultiAccountRoutingTests
{
  private static string RepoPath(string relative) =>
      Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", relative));

  [Fact]
  public void REQ011_AC02_margin_check_fails_when_broker_lacks_margin_query()
  {
    var brokers = new BrokerCapabilityDeclaration[]
    {
            new()
            {
                ClientId = new BrokerClientId("no-margin"),
                Adapter = "example",
                Venue = "SIM",
                SupportsMarginQuery = false,
                SupportsSequenceGapDetection = false,
                FilledHistoryMaxDays = 1,
                ReportedOrderRatePerSecond = 1,
                ReportedAccountQueryRatePerSecond = 1,
            },
    };
    var accounts = new TradingAccountBinding[]
    {
            new()
            {
                AccountId = new AccountId("a1"),
                DisplayName = "A1",
                ExecutionClientId = new BrokerClientId("no-margin"),
                DataClientId = new BrokerClientId("no-margin"),
            },
    };
    var catalog = new AccountBindingCatalog(accounts, brokers);
    Assert.Throws<InvalidOperationException>(
        () => BrokerLiveStartupValidator.ValidateMarginQuerySupport(catalog, marginCheckEnabled: true));
  }

  [Fact]
  public void REQ011_route_unknown_account_catalog_rejects_empty_accounts()
  {
    var brokers = new BrokerCapabilityDeclaration[]
    {
            new()
            {
                ClientId = new BrokerClientId("example-sim"),
                Adapter = "example",
                Venue = "SIM",
                SupportsMarginQuery = true,
                SupportsSequenceGapDetection = false,
                FilledHistoryMaxDays = 7,
                ReportedOrderRatePerSecond = 100,
                ReportedAccountQueryRatePerSecond = 100,
            },
    };
    Assert.Throws<InvalidOperationException>(() => _ = new AccountBindingCatalog([], brokers));
  }

  [Fact]
  public async Task Concurrent_two_accounts_keep_separate_positions()
  {
    var brokersPath = RepoPath("docs/config/samples/multi-broker/brokers.json");
    var accountsPath = RepoPath("docs/config/samples/multi-broker/accounts.json");
    var loaded = BrokerConfigDocuments.LoadRequired(brokersPath, accountsPath);
    var catalog = new AccountBindingCatalog(loaded.Accounts, loaded.Brokers);
    var holder = new IngressHolder();
    var registry = new BrokerRuntimeRegistry();
    var queries = new ExampleBrokerQueries();
    var execution = new ExampleExecutionClient(holder.Post);
    var data = new ExampleMarketDataClient(_ => { });
    registry.Register(
        new BrokerClientId(ExampleCapabilities.ClientId),
        execution,
        data,
        queries,
        queries,
        queries);
    var routing = registry.CreateRoutingExecutionClient(catalog);

    await using var kernel = TradingKernel.Create(new TradingKernelOptions
    {
      Clock = new LiveClock(),
      AccountId = new AccountId("demo-a"),
      RiskLimits = new RiskLimits { MaxNetPosition = 20, MaxOrderQuantity = 100 },
      ShutdownToken = CancellationToken.None,
      ExecutionClient = routing,
      AccountCatalog = catalog,
      RequireAccountIdOnOrders = true,
    });
    holder.Kernel = kernel;
    await kernel.StartAsync(CancellationToken.None).ConfigureAwait(true);
    kernel.RiskEngine.EnableTrading();

    var requestA = SampleOrder(new AccountId("demo-a"), new ClientOrderId("c-a"));
    var requestB = SampleOrder(new AccountId("demo-b"), new ClientOrderId("c-b"));
    kernel.Post(new SubmitOrderCommand
    {
      Request = requestA,
      CorrelationId = Guid.NewGuid(),
      CommandTimestampNs = kernel.Clock.UtcNowNs,
    });
    kernel.Post(new SubmitOrderCommand
    {
      Request = requestB,
      CorrelationId = Guid.NewGuid(),
      CommandTimestampNs = kernel.Clock.UtcNowNs,
    });

    for (var i = 0; i < 100; i++)
    {
      await kernel.FlushAsync(CancellationToken.None).ConfigureAwait(true);
      var orders = kernel.TradingCache.GetAllOrders().ToList();
      if (orders.Count >= 2)
      {
        Assert.Contains(orders, o => o.AccountId == new AccountId("demo-a"));
        Assert.Contains(orders, o => o.AccountId == new AccountId("demo-b"));
        return;
      }

      await Task.Delay(10, CancellationToken.None).ConfigureAwait(true);
    }

    Assert.Fail("Expected routed orders for both accounts.");
  }

  private static OrderRequest SampleOrder(AccountId accountId, ClientOrderId clientOrderId) =>
      new()
      {
        InstrumentId = new InstrumentId("TX"),
        Side = OrderSide.Buy,
        OrderType = OrderType.Limit,
        Quantity = new Quantity(1),
        LimitPrice = new Price(20000),
        StrategyId = new StrategyId("manual"),
        AccountId = accountId,
        ClientOrderId = clientOrderId,
      };

  private sealed class IngressHolder
  {
    public TradingKernel? Kernel { get; set; }

    public void Post(IExecutionIngressEvent ingress) => Kernel?.Post(ingress);
  }
}