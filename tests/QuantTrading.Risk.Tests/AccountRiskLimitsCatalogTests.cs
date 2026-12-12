namespace QuantTrading.Risk.Tests;

using QuantTrading.Domain;

public sealed class AccountRiskLimitsCatalogTests
{
    [Fact]
    public void REQ004_per_account_riskLimitsRef_resolves_stricter_max_order_qty()
    {
        var root = FindRepoRoot();
        var sampleDir = Path.Combine(root, "docs", "config", "samples", "multi-broker");
        var defaultPath = Path.Combine(root, "docs", "config", "risk.limits.paper.example.json");
        var accounts = new[]
        {
            new TradingAccountBinding
            {
                AccountId = new AccountId("demo-a"),
                DisplayName = "A",
                ExecutionClientId = new BrokerClientId("example-sim"),
                DataClientId = new BrokerClientId("example-sim"),
                LiveTradingEnabled = true,
            },
            new TradingAccountBinding
            {
                AccountId = new AccountId("demo-b"),
                DisplayName = "B",
                ExecutionClientId = new BrokerClientId("example-sim"),
                DataClientId = new BrokerClientId("example-sim"),
                LiveTradingEnabled = true,
                RiskLimitsRef = "risk.demo-b.json",
            },
        };

        var provider = AccountRiskLimitsCatalog.LoadRequired(defaultPath, accounts, sampleDir);

        Assert.Equal(5, provider.GetLimits(new AccountId("demo-a")).MaxOrderQuantity);
        Assert.Equal(1, provider.GetLimits(new AccountId("demo-b")).MaxOrderQuantity);
    }

    [Fact]
    public void ADR007_riskEngine_uses_per_account_limits_for_max_order_qty()
    {
        var cache = new QuantTrading.Cache.TradingCache();
        var defaultLimits = new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 5 };
        var overrides = new Dictionary<AccountId, RiskLimits>
        {
            [new AccountId("demo-b")] = new() { MaxNetPosition = 10, MaxOrderQuantity = 1 },
        };
        var provider = new ConfiguredAccountRiskLimitsProvider(defaultLimits, overrides);
        var risk = new RiskEngine(cache, provider, static () => new UtcNanoseconds(1));

        var ok = risk.ValidateOrder(new OrderRequest
        {
            InstrumentId = new InstrumentId("TX"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            Quantity = new Quantity(1),
            LimitPrice = new Price(20000),
            StrategyId = new StrategyId("t"),
            AccountId = new AccountId("demo-a"),
            ClientOrderId = new ClientOrderId("c1"),
        });
        Assert.True(ok.IsAccepted);

        var denied = risk.ValidateOrder(new OrderRequest
        {
            InstrumentId = new InstrumentId("TX"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            Quantity = new Quantity(2),
            LimitPrice = new Price(20000),
            StrategyId = new StrategyId("t"),
            AccountId = new AccountId("demo-b"),
            ClientOrderId = new ClientOrderId("c2"),
        });
        Assert.False(denied.IsAccepted);
        Assert.Equal("MAX_ORDER_QTY", denied.RejectionCode);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "QuantTrading.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}