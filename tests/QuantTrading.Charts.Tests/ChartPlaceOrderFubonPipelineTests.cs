using QuantTrading.Adapters.Fubon;
using QuantTrading.Charts;
using QuantTrading.Domain;

namespace QuantTrading.Charts.Tests;

/// <summary>
/// Chart dock JSON → <see cref="ChartOrderMapper"/> → domain <see cref="OrderRequest"/> (Fubon Neo 2.5 outbound shape).</summary>
public sealed class ChartPlaceOrderFubonPipelineTests
{
    private static readonly AccountId Account = new("acct-demo-1");

    [Theory]
    [InlineData("LIMIT", "DAY", OrderType.Limit, TimeInForce.Day, null)]
    [InlineData("MARKET", "IOC", OrderType.Market, TimeInForce.ImmediateOrCancel, null)]
    [InlineData("RANGE_MARKET", "IOC", OrderType.Market, TimeInForce.ImmediateOrCancel, "RangeMarket")]
    [InlineData("LIMIT", "FOK", OrderType.Limit, TimeInForce.FillOrKill, null)]
    public void REQ011_ChartPlaceOrderJson_MapsToFubonReadyOrderRequest(
        string chartType,
        string chartTif,
        OrderType expectedOrderType,
        TimeInForce expectedTif,
        string? expectedPriceTypeTag)
    {
        var chartJson = new ChartPlaceOrderRequest(
            Symbol: "TX-202612",
            Exchange: "TAIFEX",
            Side: "BUY",
            Type: chartType,
            Qty: 2m,
            Price: chartType == "LIMIT" ? 21000m : null,
            ClientToken: "Mchart0001",
            Account: Account.Value,
            Mode: "analyzer",
            TimeInForce: chartTif,
            SessionOverride: "Auto",
            FutOptOrderType: "Close");

        var order = ChartOrderMapper.ToOrderRequest(chartJson, Account);

        Assert.Equal(OrderSide.Buy, order.Side);
        Assert.Equal(expectedOrderType, order.OrderType);
        Assert.Equal(expectedTif, order.TimeInForce);
        Assert.Equal(new Quantity(2m), order.Quantity);
        Assert.Equal(new ClientOrderId("Mchart0001"), order.ClientOrderId);
        Assert.Equal("TX-202612", order.InstrumentId.Value);
        Assert.Equal("Close", order.Tags![ChartOrderMapper.TagFutOptOrderType]);
        Assert.Equal("Auto", order.Tags[ChartOrderMapper.TagSession]);

        if (chartType == "LIMIT")
        {
            Assert.Equal(new Price(21000m), order.LimitPrice);
        }
        else
        {
            Assert.Null(order.LimitPrice);
        }

        if (expectedPriceTypeTag is null)
        {
            Assert.False(order.Tags.ContainsKey(FubonOrderTags.PriceType));
        }
        else
        {
            Assert.Equal(expectedPriceTypeTag, order.Tags[FubonOrderTags.PriceType]);
        }
    }

    [Fact]
    public void REQ002_ChartPlaceOrder_MarketRod_RejectedInMapper()
    {
        var chartJson = new ChartPlaceOrderRequest(
            Symbol: "TX-202612",
            Exchange: "TAIFEX",
            Side: "SELL",
            Type: "MARKET",
            Qty: 1m,
            Price: null,
            ClientToken: "MktRod",
            Account: Account.Value,
            Mode: "analyzer",
            TimeInForce: "DAY");

        Assert.Throws<ArgumentException>(() => ChartOrderMapper.ToOrderRequest(chartJson, Account));
    }

    [Fact]
    public void REQ011_ChartPlaceOrder_RangeMarketRod_RejectedInMapper()
    {
        var chartJson = new ChartPlaceOrderRequest(
            Symbol: "TX-202612",
            Exchange: "TAIFEX",
            Side: "BUY",
            Type: "RANGE_MARKET",
            Qty: 1m,
            Price: null,
            ClientToken: "RmRod",
            Account: Account.Value,
            Mode: "analyzer",
            TimeInForce: "ROD");

        Assert.Throws<ArgumentException>(() => ChartOrderMapper.ToOrderRequest(chartJson, Account));
    }
}