using FubonNeo.Sdk;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Charts;
using QuantTrading.Domain;
using DomainOrderType = QuantTrading.Domain.OrderType;
using DomainTimeInForce = QuantTrading.Domain.TimeInForce;
using SdkTimeInForce = FubonNeo.Sdk.TimeInForce;

namespace QuantTrading.Charts.Tests;

/// <summary>
/// Chart dock JSON → <see cref="ChartOrderMapper"/> → domain <see cref="Order"/> → Fubon Neo 2.5 SDK payloads.</summary>
public sealed class ChartPlaceOrderFubonPipelineTests
{
    private static readonly AccountId Account = new("acct-demo-1");
    private const string BrokerSymbol = "TXF202612";

    [Theory]
    [InlineData("LIMIT", "DAY", DomainOrderType.Limit, DomainTimeInForce.Day, null)]
    [InlineData("MARKET", "IOC", DomainOrderType.Market, DomainTimeInForce.ImmediateOrCancel, null)]
    [InlineData("RANGE_MARKET", "IOC", DomainOrderType.Market, DomainTimeInForce.ImmediateOrCancel, "RangeMarket")]
    [InlineData("LIMIT", "FOK", DomainOrderType.Limit, DomainTimeInForce.FillOrKill, null)]
    public void REQ011_ChartPlaceOrderJson_MapsToFubonReadyOrderRequest(
        string chartType,
        string chartTif,
        DomainOrderType expectedOrderType,
        DomainTimeInForce expectedTif,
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

    public static TheoryData<ChartFutOptCase> FutOptMatrix => new()
    {
        new("LIMIT", "DAY", "BUY", "Auto", "Close", BsAction.Buy, FutOptPriceType.Limit, SdkTimeInForce.Rod, FutOptMarketType.Future, FutOptOrderType.Close, "21000"),
        new("LIMIT", "IOC", "SELL", "Auto", "New", BsAction.Sell, FutOptPriceType.Limit, SdkTimeInForce.Ioc, FutOptMarketType.Future, FutOptOrderType.New, "21000"),
        new("LIMIT", "FOK", "BUY", "Auto", "Auto", BsAction.Buy, FutOptPriceType.Limit, SdkTimeInForce.Fok, FutOptMarketType.Future, FutOptOrderType.Auto, "21000"),
        new("MARKET", "IOC", "SELL", "Auto", "Close", BsAction.Sell, FutOptPriceType.Market, SdkTimeInForce.Ioc, FutOptMarketType.Future, FutOptOrderType.Close, null),
        new("MARKET", "FOK", "BUY", "Auto", "New", BsAction.Buy, FutOptPriceType.Market, SdkTimeInForce.Fok, FutOptMarketType.Future, FutOptOrderType.New, null),
        new("RANGE_MARKET", "IOC", "BUY", "Auto", "Close", BsAction.Buy, FutOptPriceType.RangeMarket, SdkTimeInForce.Ioc, FutOptMarketType.Future, FutOptOrderType.Close, null),
        new("RANGE_MARKET", "FOK", "SELL", "Auto", "New", BsAction.Sell, FutOptPriceType.RangeMarket, SdkTimeInForce.Fok, FutOptMarketType.Future, FutOptOrderType.New, null),
        new("LIMIT", "DAY", "BUY", "Day", "Close", BsAction.Buy, FutOptPriceType.Limit, SdkTimeInForce.Rod, FutOptMarketType.Future, FutOptOrderType.Close, "21000"),
        new("LIMIT", "IOC", "SELL", "Night", "New", BsAction.Sell, FutOptPriceType.Limit, SdkTimeInForce.Ioc, FutOptMarketType.FutureNight, FutOptOrderType.New, "21000"),
    };

    [Theory]
    [MemberData(nameof(FutOptMatrix))]
    public void REQ011_ChartPlaceOrder_FutOptSdk_AllDropdownCombinations(ChartFutOptCase c)
    {
        var chart = ChartFutJson(c.ChartType, c.ChartTif, c.Side, c.SessionOverride, c.FutOptOrderType);
        var fut = ChartFubonSdkPipelineHelpers.ChartFutOptPayload(chart, Account, BrokerSymbol);

        Assert.Equal(c.ExpectedBuySell, fut.buySell);
        Assert.Equal(BrokerSymbol, fut.symbol);
        Assert.Equal(c.ExpectedPrice, fut.price);
        Assert.Equal(2L, fut.lot);
        Assert.Equal(c.ExpectedMarketType, fut.marketType);
        Assert.Equal(c.ExpectedPriceType, fut.priceType);
        Assert.Equal(c.ExpectedTif, fut.timeInForce);
        Assert.Equal(c.ExpectedOrderType, fut.orderType);
        Assert.Equal("Mchart0001", fut.userDef);
    }

    [Theory]
    [InlineData("LIMIT", "DAY", "BUY", null, SdkTimeInForce.Rod, PriceType.Limit, 5000L)]
    [InlineData("LIMIT", "IOC", "SELL", null, SdkTimeInForce.Ioc, PriceType.Limit, 5000L)]
    [InlineData("MARKET", "IOC", "BUY", null, SdkTimeInForce.Ioc, PriceType.Market, null)]
    public void REQ011_ChartPlaceOrder_StockSdk_CommonLot(
        string chartType,
        string chartTif,
        string side,
        string? stockLotKind,
        SdkTimeInForce expectedTif,
        PriceType expectedPriceType,
        long? expectedShares)
    {
        var chart = new ChartPlaceOrderRequest(
            Symbol: "2330",
            Exchange: "TWSE",
            Side: side,
            Type: chartType,
            Qty: chartType == "LIMIT" ? 5m : 1m,
            Price: chartType == "LIMIT" ? 500m : null,
            ClientToken: "StkChart01",
            Account: Account.Value,
            Mode: "analyzer",
            TimeInForce: chartTif,
            SessionOverride: "Auto",
            StockLotKind: stockLotKind);

        var order = ChartFubonSdkPipelineHelpers.DomainOrderFromChart(chart, Account);
        var stock = FubonNeoStockOrderCodec.ToStockOrder(order);

        Assert.Equal(side == "BUY" ? BsAction.Buy : BsAction.Sell, stock.buySell);
        Assert.Equal("2330", stock.symbol);
        Assert.Equal(expectedPriceType, stock.priceType);
        Assert.Equal(expectedTif, stock.timeInForce);
        Assert.Equal(FubonNeo.Sdk.OrderType.Stock, stock.orderType);
        Assert.Equal("StkChart01", stock.userDef);
        if (expectedShares is null)
        {
            Assert.Null(stock.price);
        }
        else
        {
            Assert.Equal("500", stock.price);
            Assert.Equal(expectedShares, stock.quantity);
        }
    }

    private static ChartPlaceOrderRequest ChartFutJson(
        string chartType,
        string chartTif,
        string side,
        string sessionOverride,
        string futOptOrderType) =>
        new(
            Symbol: "TX-202612",
            Exchange: "TAIFEX",
            Side: side,
            Type: chartType,
            Qty: 2m,
            Price: chartType == "LIMIT" ? 21000m : null,
            ClientToken: "Mchart0001",
            Account: Account.Value,
            Mode: "analyzer",
            TimeInForce: chartTif,
            SessionOverride: sessionOverride,
            FutOptOrderType: futOptOrderType);

    public sealed record ChartFutOptCase(
        string ChartType,
        string ChartTif,
        string Side,
        string SessionOverride,
        string FutOptOrderType,
        BsAction ExpectedBuySell,
        FutOptPriceType ExpectedPriceType,
        SdkTimeInForce ExpectedTif,
        FutOptMarketType ExpectedMarketType,
        FutOptOrderType ExpectedOrderType,
        string? ExpectedPrice);
}