using QuantTrading.Charts;
using QuantTrading.Domain;

namespace QuantTrading.Charts.Tests;

public sealed class ChartOrderMapperFubonColumnsTests
{
    [Fact]
    public void REQ011_ChartOrderMapper_EmitsFubonTags_OnRangeMarket()
    {
        var account = new AccountId("a1");
        var request = new ChartPlaceOrderRequest(
            Symbol: "TX-202612",
            Exchange: "TAIFEX",
            Side: "BUY",
            Type: "RANGE_MARKET",
            Qty: 1,
            Price: null,
            ClientToken: "M123",
            Account: account.Value,
            Mode: "analyzer",
            TimeInForce: "IOC",
            SessionOverride: "Auto",
            FutOptOrderType: "Close");

        var order = ChartOrderMapper.ToOrderRequest(request, account);

        Assert.Equal(TimeInForce.ImmediateOrCancel, order.TimeInForce);
        Assert.Equal("RangeMarket", order.Tags![ChartOrderMapper.TagPriceType]);
        Assert.Equal("Close", order.Tags[ChartOrderMapper.TagFutOptOrderType]);
    }
}