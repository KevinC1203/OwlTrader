using QuantTrading.Adapters.Fubon;
using QuantTrading.Domain;
using DomainOrder = QuantTrading.Domain.Order;
using DomainOrderType = QuantTrading.Domain.OrderType;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonNeoStockOrderCodecTests
{
    [Fact]
    public void REQ002_H5_CommonLot_MultipliesSharesBy1000()
    {
        var order = StockOrder(10, null);
        var broker = FubonNeoStockOrderCodec.ToStockOrder(order);
        Assert.Equal(10_000L, broker.quantity);
    }

    [Fact]
    public void REQ002_H5_MarketOrder_PriceNull()
    {
        var order = StockOrder(1, DomainOrderType.Market);
        var broker = FubonNeoStockOrderCodec.ToStockOrder(order);
        Assert.Null(broker.price);
    }

    [Fact]
    public void REQ002_H5_OddLot_PassesShareCount()
    {
        var order = StockOrder(50, null, "IntradayOdd");
        var broker = FubonNeoStockOrderCodec.ToStockOrder(order);
        Assert.Equal(50L, broker.quantity);
    }

    private static DomainOrder StockOrder(decimal qty, DomainOrderType? type, string? lotKind = null) =>
        new()
        {
            OrderId = new OrderId("1"),
            ClientOrderId = new ClientOrderId("M1"),
            InstrumentId = new InstrumentId("2330"),
            Side = OrderSide.Buy,
            OrderType = type ?? DomainOrderType.Limit,
            OriginalQuantity = new Quantity(qty),
            FilledQuantity = Quantity.Zero,
            LeavesQuantity = new Quantity(qty),
            ClosedQuantity = Quantity.Zero,
            LimitPrice = type == DomainOrderType.Market ? null : new Price(100),
            TimeInForce = TimeInForce.Day,
            Status = OrderStatus.Submitted,
            StrategyId = new StrategyId("t"),
            AccountId = new AccountId("a"),
            CreatedTimestamp = new UtcNanoseconds(1),
            UpdatedTimestamp = new UtcNanoseconds(1),
            Tags = lotKind is null
                ? null
                : new Dictionary<string, string> { [FubonOrderTags.StockLotKind] = lotKind },
        };
}