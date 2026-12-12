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
  public void REQ011_concurrent_accounts_share_client_binding_from_sample_config()
  {
    var brokersPath = RepoPath("docs/config/samples/multi-broker/brokers.json");
    var accountsPath = RepoPath("docs/config/samples/multi-broker/accounts.json");
    var loaded = BrokerConfigDocuments.LoadRequired(brokersPath, accountsPath);
    var catalog = new AccountBindingCatalog(loaded.Accounts, loaded.Brokers);
    Assert.Equal(2, catalog.List().Count);
    Assert.True(catalog.TryResolve(new AccountId("demo-a"), out var bindingA));
    Assert.True(catalog.TryResolve(new AccountId("demo-b"), out var bindingB));
    Assert.Equal(bindingA.ExecutionClientId, bindingB.ExecutionClientId);
    Assert.Equal(new BrokerClientId(ExampleCapabilities.ClientId), bindingA.ExecutionClientId);
  }

  [Fact]
  public async Task REQ011_unknown_account_id_denied_on_submit()
  {
    var catalog = new AccountBindingCatalog(
    [
      new TradingAccountBinding
      {
        AccountId = new AccountId("known"),
        DisplayName = "Known",
        ExecutionClientId = new BrokerClientId(ExampleCapabilities.ClientId),
        DataClientId = new BrokerClientId(ExampleCapabilities.ClientId),
      },
    ],
    [
      new BrokerCapabilityDeclaration
      {
        ClientId = new BrokerClientId(ExampleCapabilities.ClientId),
        Adapter = "example",
        Venue = "SIM",
        SupportsMarginQuery = true,
        SupportsSequenceGapDetection = false,
        FilledHistoryMaxDays = 7,
        ReportedOrderRatePerSecond = 100,
        ReportedAccountQueryRatePerSecond = 100,
      },
    ]);

    var holder = new IngressHolder();
    var registry = new BrokerRuntimeRegistry();
    var queries = new ExampleBrokerQueries();
    registry.Register(
        new BrokerClientId(ExampleCapabilities.ClientId),
        new ExampleExecutionClient(holder.Post),
        new ExampleMarketDataClient(_ => { }),
        queries,
        queries,
        queries);

    await using var kernel = TradingKernel.Create(new TradingKernelOptions
    {
      Clock = new LiveClock(),
      AccountId = new AccountId("known"),
      RiskLimits = new RiskLimits { MaxNetPosition = 20, MaxOrderQuantity = 100 },
      ShutdownToken = CancellationToken.None,
      ExecutionClient = registry.CreateRoutingExecutionClient(catalog),
      AccountCatalog = catalog,
      RequireAccountIdOnOrders = true,
    });
    holder.Kernel = kernel;
    await kernel.StartAsync(CancellationToken.None).ConfigureAwait(true);
    kernel.RiskEngine.EnableTrading();

    kernel.Post(new SubmitOrderCommand
    {
      Request = SampleOrder(new AccountId("unknown"), new ClientOrderId("x1")),
      CorrelationId = Guid.NewGuid(),
      CommandTimestampNs = kernel.Clock.UtcNowNs,
    });
    Order? denied = null;
    for (var i = 0; i < 100; i++)
    {
      await kernel.FlushAsync(CancellationToken.None).ConfigureAwait(true);
      var orders = kernel.TradingCache.GetAllOrders();
      if (orders.Count == 1)
      {
        denied = orders[0];
        break;
      }

      await Task.Delay(10, CancellationToken.None).ConfigureAwait(true);
    }

    Assert.NotNull(denied);
    Assert.Equal(OrderStatus.Denied, denied.Status);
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