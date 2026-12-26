using FubonNeo.Sdk;
using QuantTrading.Abstractions;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;
using DomainOrder = QuantTrading.Domain.Order;
using DomainOrderType = QuantTrading.Domain.OrderType;
using DomainTimeInForce = QuantTrading.Domain.TimeInForce;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonNeoOrderCodecTests
{
    private static readonly string InstrumentsPath = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "config", "instruments.taifex.json"));

    [Fact]
    public void REQ002_H2_SessionOverride_OptionUsesOptionNight()
    {
        var specs = TaifexInstrumentSpecificationSource.LoadFromFile(InstrumentsPath);
        var result = FubonNeoFutOptSessionResolver.Resolve(
            new InstrumentId("TXO-202612-C-18000"),
            new DateTime(2026, 12, 10, 20, 0, 0),
            specs,
            FubonSessionOverrideKind.Night);

        Assert.True(result.Accepted);
        Assert.Equal(FutOptMarketType.OptionNight, result.MarketType);
    }

    [Fact]
    public void REQ011_ChartMapperEquivalent_LimitRod_TagsPresentOnDomainOrder()
    {
        var order = FutOptDomainOrder(
            timeInForce: DomainTimeInForce.Day,
            orderType: DomainOrderType.Limit,
            priceTypeTag: null,
            sessionOverride: "Auto",
            futOptOrderType: "Close");

        Assert.Equal("Close", order.Tags![FubonOrderTags.FutOptOrderType]);
        Assert.Equal("Auto", order.Tags[FubonOrderTags.SessionOverride]);
        Assert.Equal(DomainTimeInForce.Day, order.TimeInForce);
        Assert.Equal(new Price(21000m), order.LimitPrice);

        var specs = new BrokerSymbolOnlySpecs("TXF202612");
        var futOpt = new FutOptFunctions(IntPtr.Zero);
        GC.SuppressFinalize(futOpt);
        var broker = FubonNeoOrderCodec.ToFutOptOrder(
            order,
            futOpt,
            specs,
            () => new DateTime(2026, 12, 10, 10, 0, 0));

        Assert.Equal(BsAction.Buy, broker.buySell);
        Assert.Equal(FutOptPriceType.Limit, broker.priceType);
        Assert.Equal(FubonNeo.Sdk.TimeInForce.Rod, broker.timeInForce);
        Assert.Equal(FutOptOrderType.Close, broker.orderType);
        Assert.Equal("21000", broker.price);
        Assert.Equal("Mchart0001", broker.userDef);
    }

    [Fact]
    public void REQ002_H3_OutsideAcceptance_RejectsWithoutOverride()
    {
        var specs = TaifexInstrumentSpecificationSource.LoadFromFile(InstrumentsPath);
        var result = FubonNeoFutOptSessionResolver.Resolve(
            new InstrumentId("TX-202612"),
            new DateTime(2026, 12, 10, 6, 0, 0),
            specs,
            FubonSessionOverrideKind.Auto);

        Assert.False(result.Accepted);
        Assert.NotNull(result.RejectionMessage);
    }

    private static DomainOrder FutOptDomainOrder(
        DomainTimeInForce timeInForce,
        DomainOrderType orderType,
        string? priceTypeTag,
        string sessionOverride,
        string futOptOrderType) =>
        new()
        {
            OrderId = new OrderId("1"),
            ClientOrderId = new ClientOrderId("Mchart0001"),
            InstrumentId = new InstrumentId("TX-202612"),
            Side = OrderSide.Buy,
            OrderType = orderType,
            OriginalQuantity = new Quantity(2m),
            FilledQuantity = Quantity.Zero,
            LeavesQuantity = new Quantity(2m),
            ClosedQuantity = Quantity.Zero,
            LimitPrice = orderType == DomainOrderType.Limit ? new Price(21000m) : null,
            TimeInForce = timeInForce,
            Status = OrderStatus.Submitted,
            StrategyId = new StrategyId("manual-chart"),
            AccountId = new AccountId("acct-demo-1"),
            CreatedTimestamp = new UtcNanoseconds(1),
            UpdatedTimestamp = new UtcNanoseconds(1),
            Tags = BuildTags(sessionOverride, futOptOrderType, priceTypeTag),
        };

    private static Dictionary<string, string> BuildTags(
        string sessionOverride,
        string futOptOrderType,
        string? priceTypeTag)
    {
        var tags = new Dictionary<string, string>
        {
            [FubonOrderTags.SessionOverride] = sessionOverride,
            [FubonOrderTags.FutOptOrderType] = futOptOrderType,
        };
        if (priceTypeTag is not null)
        {
            tags[FubonOrderTags.PriceType] = priceTypeTag;
        }

        return tags;
    }

    private sealed class BrokerSymbolOnlySpecs : IInstrumentSpecificationSource
    {
        private readonly string _symbol;

        public BrokerSymbolOnlySpecs(string symbol) => _symbol = symbol;

        public InstrumentSpecificationValidation ValidateOrder(
            OrderRequest request,
            TradingSessionKind sessionKind,
            bool requireVerifiedProducts) =>
            InstrumentSpecificationValidation.Accept();

        public string? TryGetBrokerOrderSymbol(InstrumentId instrumentId) => _symbol;
    }
}