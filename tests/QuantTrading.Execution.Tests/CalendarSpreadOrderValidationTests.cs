using QuantTrading.Abstractions;
using QuantTrading.Cache;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.Risk;

namespace QuantTrading.Execution.Tests;

public sealed class CalendarSpreadOrderValidationTests
{
    [Theory]
    [InlineData(-12.5)]
    [InlineData(0)]
    [InlineData(5.5)]
    public void REQ014_AC01_SpreadLimitOrder_AllowsZeroAndNegativePrice_WithRodOrIoc(decimal price)
    {
        var reqIoc = CreateSpreadRequest(limitPrice: price, tif: TimeInForce.ImmediateOrCancel, near: "TXF202607", far: "TXF202608");
        Assert.True(OrderPreSubmitValidator.TryValidate(reqIoc, out _, out _));

        var reqRod = CreateSpreadRequest(limitPrice: price, tif: TimeInForce.Day, near: "TXF202607", far: "TXF202608");
        Assert.True(OrderPreSubmitValidator.TryValidate(reqRod, out _, out _));
    }

    [Fact]
    public void REQ014_AC01_SpreadOrder_RejectsReversedLegOrder_AndRejectsFok()
    {
        var reversed = CreateSpreadRequest(limitPrice: -5m, tif: TimeInForce.ImmediateOrCancel, near: "TXF202608", far: "TXF202607");
        Assert.False(OrderPreSubmitValidator.TryValidate(reversed, out var code1, out _));
        Assert.Equal("REQ014_SPREAD_LEG_ORDER", code1);

        var fok = CreateSpreadRequest(limitPrice: -5m, tif: TimeInForce.FillOrKill, near: "TXF202607", far: "TXF202608");
        Assert.False(OrderPreSubmitValidator.TryValidate(fok, out var code2, out _));
        Assert.Equal("REQ014_SPREAD_TIF", code2);
    }

    [Fact]
    public void REQ014_AC01_SpreadOrder_RejectsEqualMonths_AndMismatchedProductRoots()
    {
        var equal = CreateSpreadRequest(limitPrice: 0m, tif: TimeInForce.Day, near: "TXF202607", far: "TXF202607");
        Assert.False(OrderPreSubmitValidator.TryValidate(equal, out var codeEqual, out _));
        Assert.Equal("REQ014_SPREAD_LEG_ORDER", codeEqual);

        var mismatchedRoot = CreateSpreadRequest(limitPrice: 0m, tif: TimeInForce.Day, near: "TXF202607", far: "MXF202608");
        Assert.False(OrderPreSubmitValidator.TryValidate(mismatchedRoot, out var codeRoot, out _));
        Assert.Equal("REQ014_SPREAD_LEG_ORDER", codeRoot);
    }

    [Fact]
    public void REQ014_AC01_SpreadOrder_AcceptsSpreadSymbolAsInstrumentId_AndChecksTickAlignmentWithSpecs()
    {
        var spreadRequest = new OrderRequest
        {
            InstrumentId = new InstrumentId("TX-202607/202608"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            Quantity = new Quantity(1m),
            LimitPrice = new Price(-12m),
            TimeInForce = TimeInForce.ImmediateOrCancel,
            StrategyId = new StrategyId("s"),
            ClientOrderId = new ClientOrderId("SP101"),
            SecondLeg = new OrderSpreadLeg(new InstrumentId("TX-202608"), OrderSide.Sell),
        };

        var specs = new TickOnlySpecSource(tickSize: 1m);
        Assert.True(OrderPreSubmitValidator.TryValidate(spreadRequest, out _, out _, specs));
        Assert.True(OrderPreSubmitValidator.TryValidate(spreadRequest with { LimitPrice = Price.Zero }, out _, out _, specs));

        Assert.False(OrderPreSubmitValidator.TryValidate(
            spreadRequest with { LimitPrice = new Price(-12.5m) },
            out var tickCode,
            out _,
            specs));
        Assert.Equal("REQ000_TICK", tickCode);
    }

    [Fact]
    public void REQ014_AC01_SingleLegLimitOrder_StillRejectsNonPositivePrice()
    {
        var single = CreateSingleLegRequest(limitPrice: -5m);
        Assert.False(OrderPreSubmitValidator.TryValidate(single, out var code, out _));
        Assert.Equal("SHAPE", code);

        var singleZero = CreateSingleLegRequest(limitPrice: 0m);
        Assert.False(OrderPreSubmitValidator.TryValidate(singleZero, out var zeroCode, out _));
        Assert.Equal("SHAPE", zeroCode);
    }

    [Fact]
    public void REQ014_AC01_ExecutionEngine_PreservesSecondLegOnInitializedOrder()
    {
        var cache = new TradingCache();
        var risk = new RiskEngine(
            cache,
            new RiskLimits { MaxOrderQuantity = 10, MaxNetPosition = 10 },
            static () => new UtcNanoseconds(1_000));
        Order? captured = null;
        var engine = new ExecutionEngine(
            cache,
            risk,
            static () => new UtcNanoseconds(1_000),
            publishOrderEvent: evt => captured = evt.Order);

        var request = CreateSpreadRequest(limitPrice: -10m, tif: TimeInForce.ImmediateOrCancel, near: "TXF202607", far: "TXF202608");
        engine.SubmitOrder(new SubmitOrderCommand
        {
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = 1_000,
            Request = request,
        });

        Assert.NotNull(captured);
        Assert.True(captured!.IsSpreadOrder);
        Assert.Equal(request.SecondLeg, captured.SecondLeg);
        Assert.Equal(OrderStatus.PendingSubmit, captured.Status);
    }

    private static OrderRequest CreateSpreadRequest(
        decimal limitPrice,
        TimeInForce tif,
        string near,
        string far)
    {
        return new OrderRequest
        {
            InstrumentId = new InstrumentId(near),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            Quantity = new Quantity(1m),
            LimitPrice = new Price(limitPrice),
            TimeInForce = tif,
            StrategyId = new StrategyId("scanner"),
            ClientOrderId = new ClientOrderId("SP1"),
            SecondLeg = new OrderSpreadLeg(new InstrumentId(far), OrderSide.Sell),
        };
    }

    private static OrderRequest CreateSingleLegRequest(decimal limitPrice)
    {
        return new OrderRequest
        {
            InstrumentId = new InstrumentId("TX-202607"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            Quantity = new Quantity(1m),
            LimitPrice = new Price(limitPrice),
            TimeInForce = TimeInForce.Day,
            StrategyId = new StrategyId("single"),
            ClientOrderId = new ClientOrderId("S1"),
        };
    }

    private sealed class TickOnlySpecSource : IInstrumentSpecificationSource
    {
        private readonly decimal _tickSize;

        public TickOnlySpecSource(decimal tickSize) => _tickSize = tickSize;

        public InstrumentSpecificationValidation ValidateOrder(
            OrderRequest request,
            TradingSessionKind sessionKind,
            bool requireVerifiedProducts)
        {
            if (request.OrderType == OrderType.Limit && request.LimitPrice is { } lp)
            {
                if (lp.Value < 0m)
                {
                    return InstrumentSpecificationValidation.Reject("REQ000_TICK", "Negative price not in tick table.");
                }

                if (lp.Value % _tickSize != 0m)
                {
                    return InstrumentSpecificationValidation.Reject("REQ000_TICK", $"Limit price {lp.Value} not aligned to tick {_tickSize}.");
                }
            }

            return InstrumentSpecificationValidation.Accept();
        }

        public string? TryGetBrokerOrderSymbol(InstrumentId instrumentId) => "TXF";
    }
}
