using FubonNeo.Sdk;
using QuantTrading.Abstractions;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Charts;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;
using DomainOrder = QuantTrading.Domain.Order;

namespace QuantTrading.Charts.Tests;

internal static class ChartFubonSdkPipelineHelpers
{
    internal static FutOptFunctions SuppressedFutOptFunctions()
    {
        var futOpt = new FutOptFunctions(IntPtr.Zero);
        GC.SuppressFinalize(futOpt);
        return futOpt;
    }

    internal static StockFunctions SuppressedStockFunctions()
    {
        var stock = new StockFunctions(IntPtr.Zero);
        GC.SuppressFinalize(stock);
        return stock;
    }
    internal static readonly string InstrumentsPath = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "config", "instruments.taifex.json"));

    internal static readonly DateTime TaipeiDaySession = new(2026, 12, 10, 10, 0, 0);

    internal static DomainOrder DomainOrderFromChart(
        ChartPlaceOrderRequest chart,
        AccountId accountId,
        UtcNanoseconds now = default) =>
        OrderFromRequest(ChartOrderMapper.ToOrderRequest(chart, accountId), now);

    internal static DomainOrder OrderFromRequest(OrderRequest request, UtcNanoseconds now = default)
    {
        now = now.Value == 0 ? new UtcNanoseconds(1) : now;
        return new DomainOrder
        {
            OrderId = new OrderId("pipeline-test-1"),
            ClientOrderId = request.ClientOrderId,
            InstrumentId = request.InstrumentId,
            Side = request.Side,
            OrderType = request.OrderType,
            OriginalQuantity = request.Quantity,
            FilledQuantity = Quantity.Zero,
            LeavesQuantity = request.Quantity,
            ClosedQuantity = Quantity.Zero,
            LimitPrice = request.LimitPrice,
            TimeInForce = request.TimeInForce,
            Status = OrderStatus.Initialized,
            StrategyId = request.StrategyId,
            AccountId = request.AccountId,
            CreatedTimestamp = now,
            UpdatedTimestamp = now,
            Tags = request.Tags,
        };
    }

    internal static FutOptOrder ChartFutOptPayload(
        ChartPlaceOrderRequest chart,
        AccountId accountId,
        string brokerSymbol,
        DateTime? taipeiClock = null)
    {
        var specs = new BrokerSymbolOverlaySpecs(
            TaifexInstrumentSpecificationSource.LoadFromFile(InstrumentsPath),
            brokerSymbol);
        var order = DomainOrderFromChart(chart, accountId);
        var futOpt = SuppressedFutOptFunctions();
        return FubonNeoOrderCodec.ToFutOptOrder(
            order,
            futOpt,
            specs,
            () => taipeiClock ?? TaipeiDaySession);
    }

    internal sealed class BrokerSymbolOverlaySpecs : IInstrumentSpecificationSource
    {
        private readonly IInstrumentSpecificationSource _inner;
        private readonly string _brokerOrderSymbol;

        public BrokerSymbolOverlaySpecs(IInstrumentSpecificationSource inner, string brokerOrderSymbol)
        {
            _inner = inner;
            _brokerOrderSymbol = brokerOrderSymbol;
        }

        public InstrumentSpecificationValidation ValidateOrder(
            OrderRequest request,
            TradingSessionKind sessionKind,
            bool requireVerifiedProducts) =>
            _inner.ValidateOrder(request, sessionKind, requireVerifiedProducts);

        public string? TryGetBrokerOrderSymbol(InstrumentId instrumentId) => _brokerOrderSymbol;

        public string? TryGetBrokerMarketDataSymbol(InstrumentId instrumentId) => _brokerOrderSymbol;
    }
}