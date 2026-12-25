using QuantTrading.Domain;
using QuantTrading.Execution;

namespace QuantTrading.Execution.Tests;

public sealed class OrderPreSubmitValidatorUserDefTests
{
    [Fact]
    public void REQ002_AC24_RejectsLongClientId()
    {
        var request = new OrderRequest
        {
            InstrumentId = new InstrumentId("TX-202612"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            Quantity = new Quantity(1),
            LimitPrice = new Price(1),
            StrategyId = new StrategyId("s"),
            ClientOrderId = new ClientOrderId("12345678901"),
        };

        Assert.False(OrderPreSubmitValidator.TryValidate(request, out var code, out _));
        Assert.Equal("REQ002_USERDEF_LENGTH", code);
    }

    [Fact]
    public void REQ002_H4_CompactGenerator_PassesValidator()
    {
        var request = new OrderRequest
        {
            InstrumentId = new InstrumentId("TX-202612"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            Quantity = new Quantity(1),
            LimitPrice = new Price(1),
            StrategyId = new StrategyId("s"),
            ClientOrderId = CompactClientOrderIdGenerator.Next('M'),
        };

        Assert.True(OrderPreSubmitValidator.TryValidate(request, out _, out _));
    }
}