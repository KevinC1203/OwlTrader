using QuantTrading.Charts;
using QuantTrading.Domain;

namespace QuantTrading.Charts.Tests;

public sealed class ChartOrderMapperTests
{
    [Fact]
    public void REQ011_ChartOrderMapper_BuildsLimitOrderRequest()
    {
        var account = new AccountId("acct-demo-1");
        var request = new ChartPlaceOrderRequest(
            Symbol: "TX",
            Exchange: "TAIFEX",
            Side: "BUY",
            Type: "LIMIT",
            Qty: 2m,
            Price: 21000m,
            ClientToken: "tok-1",
            Account: account.Value,
            Mode: "analyzer");

        var order = ChartOrderMapper.ToOrderRequest(request, account);

        Assert.Equal(OrderSide.Buy, order.Side);
        Assert.Equal(OrderType.Limit, order.OrderType);
        Assert.Equal(new Quantity(2m), order.Quantity);
        Assert.Equal(new Price(21000m), order.LimitPrice);
        Assert.Equal(account, order.AccountId);
        Assert.Equal(new ClientOrderId("tok-1"), order.ClientOrderId);
        Assert.Equal(ChartOrderMapper.ManualChartStrategyId, order.StrategyId);
    }

    [Fact]
    public void REQ011_ChartOrderMapper_RejectsUnsupportedStopType()
    {
        var account = new AccountId("acct-demo-1");
        var request = new ChartPlaceOrderRequest(
            Symbol: "TX",
            Exchange: "TAIFEX",
            Side: "SELL",
            Type: "SL",
            Qty: 1m,
            Price: 20900m,
            ClientToken: null,
            Account: null,
            Mode: "analyzer");

        Assert.Throws<ArgumentException>(() => ChartOrderMapper.ToOrderRequest(request, account));
    }

    [Fact]
    public void REQ002_ChartOrderMapper_MarketOrder_DefaultsToIoc()
    {
        var account = new AccountId("acct-demo-1");
        var request = new ChartPlaceOrderRequest(
            Symbol: "TX",
            Exchange: "TAIFEX",
            Side: "SELL",
            Type: "MARKET",
            Qty: 1m,
            Price: null,
            ClientToken: "clsMkt",
            Account: account.Value,
            Mode: "analyzer");

        var order = ChartOrderMapper.ToOrderRequest(request, account);

        Assert.Equal(TimeInForce.ImmediateOrCancel, order.TimeInForce);
    }

    [Fact]
    public void REQ011_ChartOrderMapper_MapsIocTimeInForce()
    {
        var account = new AccountId("acct-demo-1");
        var request = new ChartPlaceOrderRequest(
            Symbol: "TX",
            Exchange: "TAIFEX",
            Side: "BUY",
            Type: "LIMIT",
            Qty: 1m,
            Price: 21000m,
            ClientToken: null,
            Account: null,
            Mode: "analyzer",
            TimeInForce: "IOC");

        var order = ChartOrderMapper.ToOrderRequest(request, account);

        Assert.Equal(TimeInForce.ImmediateOrCancel, order.TimeInForce);
    }
}