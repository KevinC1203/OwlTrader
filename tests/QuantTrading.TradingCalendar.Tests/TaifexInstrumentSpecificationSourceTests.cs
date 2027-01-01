namespace QuantTrading.TradingCalendar.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class TaifexInstrumentSpecificationSourceTests
{
    [Fact]
    public void REQ000_AC02_unknown_instrument_denied()
    {
        var source = LoadRepoConfig();
        var request = new OrderRequest
        {
            InstrumentId = new InstrumentId("ZZ-202612"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            Quantity = new Quantity(1),
            LimitPrice = new Price(100),
            StrategyId = new StrategyId("s1"),
            AccountId = new AccountId("acc1"),
            ClientOrderId = new ClientOrderId("u1"),
        };

        var result = source.ValidateOrder(request, TradingSessionKind.Day, requireVerifiedProducts: false);
        Assert.False(result.IsValid);
        Assert.Equal("REQ000_UNKNOWN_INSTRUMENT", result.Code);
    }

    [Fact]
    public void REQ000_AC04_tick_alignment_enforced()
    {
        var path = Path.Combine(Path.GetTempPath(), $"qt-inst-{Guid.NewGuid():N}.json");
        File.WriteAllText(
            path,
            """
            {
              "products": [
                {
                  "productCode": "TST",
                  "multiplier": 1,
                  "verified": true,
                  "tickTable": [
                    { "fromPrice": 0, "tick": 0.1 },
                    { "fromPrice": 100, "tick": 0.5 }
                  ],
                  "sessions": { "day": ["08:45","13:45"] },
                  "maxOrderQty": { "limit": { "day": 100, "night": 100 } }
                }
              ]
            }
            """);

        var source = TaifexInstrumentSpecificationSource.LoadFromFile(path);
        var request = new OrderRequest
        {
            InstrumentId = new InstrumentId("TST-202612"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            Quantity = new Quantity(1),
            LimitPrice = new Price(100.1m),
            StrategyId = new StrategyId("s1"),
            AccountId = new AccountId("acc1"),
            ClientOrderId = new ClientOrderId("tick01"),
        };

        var result = source.ValidateOrder(request, TradingSessionKind.Day, requireVerifiedProducts: false);
        Assert.False(result.IsValid);
        Assert.Equal("REQ000_TICK", result.Code);
    }

  [Fact]
  public void REQ000_AC07_unverified_product_denied_for_live()
  {
      var source = LoadUnverifiedFixture();
      var request = new OrderRequest
      {
          InstrumentId = new InstrumentId("TX-202612"),
          Side = OrderSide.Buy,
          OrderType = OrderType.Limit,
          Quantity = new Quantity(1),
          LimitPrice = new Price(100),
          StrategyId = new StrategyId("s1"),
          AccountId = new AccountId("acc1"),
          ClientOrderId = new ClientOrderId("vf01"),
      };

      var result = source.ValidateOrder(request, TradingSessionKind.Day, requireVerifiedProducts: true);
      Assert.False(result.IsValid);
      Assert.Equal("REQ000_UNVERIFIED", result.Code);
  }

    [Fact]
    public void REQ000_AC07_missing_broker_order_symbol_denied_for_live()
    {
        var source = LoadRepoConfig();
        var request = new OrderRequest
        {
            InstrumentId = new InstrumentId("TX-202612"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            Quantity = new Quantity(1),
            LimitPrice = new Price(21000),
            StrategyId = new StrategyId("s1"),
            AccountId = new AccountId("acc1"),
            ClientOrderId = new ClientOrderId("nosym01"),
        };

        var result = source.ValidateOrder(request, TradingSessionKind.Day, requireVerifiedProducts: true);
        Assert.False(result.IsValid);
        Assert.Equal("REQ000_MISSING_ORDER_SYMBOL", result.Code);
        Assert.Contains("brokerSymbols.order", result.Reason, StringComparison.OrdinalIgnoreCase);
    }

    private static TaifexInstrumentSpecificationSource LoadRepoConfig()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "docs", "config", "instruments.taifex.json"));
        return TaifexInstrumentSpecificationSource.LoadFromFile(path);
    }

    private static TaifexInstrumentSpecificationSource LoadUnverifiedFixture()
    {
        var path = Path.Combine(Path.GetTempPath(), $"qt-inst-unverified-{Guid.NewGuid():N}.json");
        File.WriteAllText(
            path,
            """
            {
              "products": [
                {
                  "productCode": "TX",
                  "multiplier": 200,
                  "verified": false,
                  "tickTable": [ { "fromPrice": 0, "tick": 1 } ],
                  "sessions": { "day": ["08:45","13:45"] },
                  "maxOrderQty": { "limit": { "day": 100, "night": 100 } }
                }
              ]
            }
            """);
        return TaifexInstrumentSpecificationSource.LoadFromFile(path);
    }
}