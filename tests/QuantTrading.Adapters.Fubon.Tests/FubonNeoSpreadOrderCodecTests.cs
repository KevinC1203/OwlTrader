using FubonNeo.Sdk;
using QuantTrading.Abstractions;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;
using DomainOrder = QuantTrading.Domain.Order;
using DomainOrderType = QuantTrading.Domain.OrderType;
using DomainTimeInForce = QuantTrading.Domain.TimeInForce;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonNeoSpreadOrderCodecTests
{
    private static readonly string InstrumentsPath = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "config", "instruments.taifex.json"));

    private static DateTime DayClock() => new(2026, 7, 10, 10, 0, 0);

    private static FutOptFunctions CreateStubFutOpt()
    {
        var futOpt = new FutOptFunctions(IntPtr.Zero);
        GC.SuppressFinalize(futOpt);
        return futOpt;
    }

    [Fact]
    public void REQ014_AC03_ToFutOptOrder_EncodesNearAndFarLegs_WithNegativeSpreadPrice_WhenApproved()
    {
        var stubFutOpt = CreateStubFutOpt();
        var specs = new PerLegBrokerSymbolSpecs(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["TXF202607"] = "TXFG6",
            ["TXF202608"] = "TXFH6",
        });

        var order = CreateSpreadDomainOrder(
            "TXF202607/202608",
            "TXF202607",
            OrderSide.Buy,
            "TXF202608",
            OrderSide.Sell,
            limitPrice: -12m,
            tif: DomainTimeInForce.ImmediateOrCancel);

        var result = FubonNeoOrderCodec.ToFutOptOrder(
            order,
            stubFutOpt,
            specs,
            DayClock,
            allowCalendarSpreadOrders: true);

        Assert.Equal(BsAction.Buy, result.buySell);
        Assert.Equal("TXFG6", result.symbol);
        Assert.Equal(BsAction.Sell, result.buySell2);
        Assert.Equal("TXFH6", result.symbol2);
        Assert.Equal("-12", result.price);
        Assert.Equal(FubonNeo.Sdk.TimeInForce.Ioc, result.timeInForce);
        Assert.Equal(FutOptPriceType.Limit, result.priceType);
        Assert.Equal(FutOptMarketType.Future, result.marketType);
        Assert.Equal("SP0001", result.userDef);
    }

    [Fact]
    public void REQ014_AC03_ToFutOptOrder_EncodesZeroAndPrefixSpecs_WithRod_WhenApproved()
    {
        var stubFutOpt = CreateStubFutOpt();
        var prefixSpecs = new PrefixBrokerSymbolSpecs("TXF");

        var zeroOrder = CreateSpreadDomainOrder(
            "TXF202607/202608",
            "TXF202607",
            OrderSide.Sell,
            "TXF202608",
            OrderSide.Buy,
            limitPrice: 0m,
            tif: DomainTimeInForce.Day);

        var result = FubonNeoOrderCodec.ToFutOptOrder(
            zeroOrder,
            stubFutOpt,
            prefixSpecs,
            DayClock,
            allowCalendarSpreadOrders: true);

        Assert.Equal(BsAction.Sell, result.buySell);
        Assert.Equal("TXFG6", result.symbol);
        Assert.Equal(BsAction.Buy, result.buySell2);
        Assert.Equal("TXFH6", result.symbol2);
        Assert.Equal("0", result.price);
        Assert.Equal(FubonNeo.Sdk.TimeInForce.Rod, result.timeInForce);
    }

    [Fact]
    public void REQ014_AC03_ToFutOptOrder_RejectsSpread_WhenApprovalGateIsFalse_OrLegsReversed_OrFok()
    {
        var stubFutOpt = CreateStubFutOpt();
        var specs = new PrefixBrokerSymbolSpecs("TXF");

        var order = CreateSpreadDomainOrder(
            "TXF202607/202608",
            "TXF202607",
            OrderSide.Buy,
            "TXF202608",
            OrderSide.Sell,
            limitPrice: 0m,
            tif: DomainTimeInForce.Day);

        var gateEx = Assert.Throws<InvalidOperationException>(() =>
            FubonNeoOrderCodec.ToFutOptOrder(order, stubFutOpt, specs, DayClock, allowCalendarSpreadOrders: false));
        Assert.Contains("ADR-009", gateEx.Message, StringComparison.Ordinal);
        Assert.Contains("EnableLiveCalendarSpreadOrders=true", gateEx.Message, StringComparison.Ordinal);

        // Default parameter value must also deny spread orders.
        Assert.Throws<InvalidOperationException>(() =>
            FubonNeoOrderCodec.ToFutOptOrder(order, stubFutOpt, specs, DayClock));

        var reversed = CreateSpreadDomainOrder(
            "TXF202608/202607",
            "TXF202608",
            OrderSide.Buy,
            "TXF202607",
            OrderSide.Sell,
            limitPrice: -5m,
            tif: DomainTimeInForce.Day);

        Assert.Throws<InvalidOperationException>(() =>
            FubonNeoOrderCodec.ToFutOptOrder(reversed, stubFutOpt, specs, DayClock, allowCalendarSpreadOrders: true));

        var fok = CreateSpreadDomainOrder(
            "TXF202607/202608",
            "TXF202607",
            OrderSide.Buy,
            "TXF202608",
            OrderSide.Sell,
            limitPrice: -5m,
            tif: DomainTimeInForce.FillOrKill);

        Assert.Throws<InvalidOperationException>(() =>
            FubonNeoOrderCodec.ToFutOptOrder(fok, stubFutOpt, specs, DayClock, allowCalendarSpreadOrders: true));
    }

    [Fact]
    public void REQ014_AC03_ParseBooksMessage_PopulatesFiveLevelsIncludingNegativeSpreadPrices()
    {
        const string json = """{"event":"data","data":{"symbol":"TXFG6/H6","bids":[{"price":-12,"size":5},{"price":-13,"size":9}],"asks":[{"price":-11,"size":4},{"price":-10,"size":7}],"time":1700000000000000}}""";
        var events = FubonNeoBooksMessageParser.ParseBooksMessage(json, null, () => new UtcNanoseconds(1));
        var q = Assert.Single(events).Quote;
        Assert.Equal("TXFG6/H6", q.InstrumentId.Value);
        Assert.Equal(-12m, q.BidPrice.Value);
        Assert.Equal(-11m, q.AskPrice.Value);
        Assert.Equal(5m, q.BidSize.Value);
        Assert.Equal(4m, q.AskSize.Value);
        Assert.NotNull(q.Bids);
        Assert.NotNull(q.Asks);
        Assert.Equal(2, q.Bids!.Count);
        Assert.Equal(2, q.Asks!.Count);
        Assert.Equal(-13m, q.Bids[1].Price.Value);
        Assert.Equal(9m, q.Bids[1].Size.Value);
        Assert.Equal(-10m, q.Asks[1].Price.Value);
        Assert.Equal(7m, q.Asks[1].Size.Value);

        // Verify cap at 5 levels and zero-price preservation.
        const string sixLevelJson = """
            {
              "event": "data",
              "data": {
                "symbol": "TXFG6/H6",
                "bids": [
                  {"price": 0, "size": 1},
                  {"price": -1, "size": 2},
                  {"price": -2, "size": 3},
                  {"price": -3, "size": 4},
                  {"price": -4, "size": 5},
                  {"price": -5, "size": 6}
                ],
                "asks": [
                  {"price": 1, "size": 1},
                  {"price": 2, "size": 2},
                  {"price": 3, "size": 3},
                  {"price": 4, "size": 4},
                  {"price": 5, "size": 5},
                  {"price": 6, "size": 6}
                ],
                "time": 1700000000000000
              }
            }
            """;

        var cappedEvents = FubonNeoBooksMessageParser.ParseBooksMessage(sixLevelJson, null, () => new UtcNanoseconds(2));
        var capped = Assert.Single(cappedEvents).Quote;
        Assert.Equal(0m, capped.BidPrice.Value);
        Assert.Equal(5, capped.Bids!.Count);
        Assert.Equal(5, capped.Asks!.Count);
        Assert.Equal(-4m, capped.Bids[4].Price.Value);
        Assert.Equal(5m, capped.Asks[4].Price.Value);
    }

    [Fact]
    public void REQ014_AC03_ParseTradesMessage_PreservesZeroAndNegativeSpreadTradePrices()
    {
        const string spreadTradeJson = """
            {
              "event": "data",
              "channel": "trades",
              "data": {
                "symbol": "TXFG6/H6",
                "trades": [{"price": -12, "size": 2}, {"price": 0, "size": 1}],
                "serial": 42,
                "time": 1702956487023000
              }
            }
            """;

        var events = FubonNeoTradeMessageParser.ParseTradesMessage(spreadTradeJson, null, () => new UtcNanoseconds(1));
        Assert.Equal(2, events.Count);
        Assert.Equal(-12m, events[0].Trade.Price.Value);
        Assert.Equal(2m, events[0].Trade.Quantity.Value);
        Assert.Equal(0m, events[1].Trade.Price.Value);
        Assert.Equal(1m, events[1].Trade.Quantity.Value);
    }

    [Fact]
    public void REQ014_AC03_SpreadExecutionReport_WithLeg2Fields_CorrelatesToOriginalSpreadOrder()
    {
        var clientId = new BrokerClientId("fubon-1");
        var futAcct = new TradingAccountBinding
        {
            AccountId = new AccountId("fubon-1-fut-1"),
            DisplayName = "Fubon Futures",
            ExecutionClientId = clientId,
            DataClientId = clientId,
            FubonBranchNo = "F002000",
            FubonAccountNumber = "1111111",
            FubonAccountType = "futopt",
        };
        var catalog = new FakeAccountBindingCatalog([futAcct]);
        var specs = TaifexInstrumentSpecificationSource.LoadFromFile(InstrumentsPath);

        var events = new List<IExecutionIngressEvent>();
        var book = new FubonNeoOrderResultBook();
        var publisher = new FubonIngressPublisher(events.Add);
        var router = new FubonNeoIngressRouter(
            publisher,
            book,
            _ => OrderStatus.Submitted,
            () => new UtcNanoseconds(1_000),
            events.Add,
            specifications: specs,
            catalog: catalog,
            clientId: clientId);

        var spreadOrderId = new OrderId("ord-spread-1");
        var spreadClientOrderId = new ClientOrderId("SP0001");
        var spreadInstrumentId = new InstrumentId("TXF202607/202608");
        book.RememberPendingOrder(spreadOrderId, spreadClientOrderId, spreadInstrumentId);

        var orderReport = CreateSpreadOrderResult(
            branchNo: "F002000",
            account: "1111111",
            orderNo: "VORD-SP-1",
            userDef: "SP0001",
            status: 10,
            price: -12d);
        router.HandleFutOptOrderResult(orderReport, isChanged: false);

        Assert.Single(events);
        Assert.Equal(futAcct.AccountId, book.ResolveAccountId(spreadOrderId));
        Assert.Equal(
            spreadOrderId,
            book.ResolveOrderIdByVenueOrderId(FubonBrokerOrderChannel.FutOpt, futAcct.AccountId, "VORD-SP-1"));

        // 1) Fill callback carrying ClientOrderId (userDef) + leg-2 fields + negative fill price.
        var negativeFillData = CreateSpreadFill(
            branchNo: "F002000",
            account: "1111111",
            orderNo: "VORD-SP-1",
            filledNo: "F-SP-1",
            userDef: "SP0001",
            filledPrice: -12d);
        router.HandleFutOptFill(negativeFillData);

        Assert.Equal(2, events.Count);
        var negFill = Assert.IsType<BrokerFillReceivedIngress>(events[1]);
        Assert.Equal(spreadOrderId, negFill.Fill.OrderId);
        Assert.Equal(spreadInstrumentId, negFill.Fill.InstrumentId);
        Assert.Equal(-12m, negFill.Fill.Price.Value);
        Assert.Equal(1m, negFill.Fill.Quantity.Value);

        // 2) Fill callback with empty userDef (correlates via VenueOrderId orderNo) + zero fill price.
        var zeroFillNoUserDef = CreateSpreadFill(
            branchNo: "F002000",
            account: "1111111",
            orderNo: "VORD-SP-1",
            filledNo: "F-SP-2",
            userDef: null,
            filledPrice: 0d);
        router.HandleFutOptFill(zeroFillNoUserDef);

        Assert.Equal(3, events.Count);
        var zeroFill = Assert.IsType<BrokerFillReceivedIngress>(events[2]);
        Assert.Equal(spreadOrderId, zeroFill.Fill.OrderId);
        Assert.Equal(spreadInstrumentId, zeroFill.Fill.InstrumentId);
        Assert.Equal(0m, zeroFill.Fill.Price.Value);

        // 3) Standalone FubonNeoFillCodec.ToDomainFill without tracked instrument preserves spread symbol & negative price.
        var standaloneFill = FubonNeoFillCodec.ToDomainFill(
            negativeFillData,
            futAcct.AccountId,
            () => new UtcNanoseconds(2_000),
            specs);
        Assert.Equal("TX-202607/202608", standaloneFill.InstrumentId.Value);
        Assert.Equal(-12m, standaloneFill.Price.Value);
    }

    [Fact]
    public void REQ014_AC03_VenueOrderIdCorrelation_IsolatesAcrossChannelsAndMultipleAccounts_WhenUserDefAbsent()
    {
        var clientId = new BrokerClientId("fubon-1");
        var futAcct1 = new TradingAccountBinding
        {
            AccountId = new AccountId("fubon-1-fut-1"),
            DisplayName = "Fubon Futures 1",
            ExecutionClientId = clientId,
            DataClientId = clientId,
            FubonBranchNo = "F002000",
            FubonAccountNumber = "1111111",
            FubonAccountType = "futopt",
        };
        var futAcct2 = new TradingAccountBinding
        {
            AccountId = new AccountId("fubon-1-fut-2"),
            DisplayName = "Fubon Futures 2",
            ExecutionClientId = clientId,
            DataClientId = clientId,
            FubonBranchNo = "F002000",
            FubonAccountNumber = "2222222",
            FubonAccountType = "futopt",
        };
        var stockAcct = new TradingAccountBinding
        {
            AccountId = new AccountId("fubon-1-stk-1"),
            DisplayName = "Fubon Stock 1",
            ExecutionClientId = clientId,
            DataClientId = clientId,
            FubonBranchNo = "9809",
            FubonAccountNumber = "3333333",
            FubonAccountType = "stock",
        };

        var catalog = new FakeAccountBindingCatalog([futAcct1, futAcct2, stockAcct]);
        var specs = TaifexInstrumentSpecificationSource.LoadFromFile(InstrumentsPath);
        var events = new List<IExecutionIngressEvent>();
        var book = new FubonNeoOrderResultBook();
        var publisher = new FubonIngressPublisher(events.Add);
        var router = new FubonNeoIngressRouter(
            publisher,
            book,
            _ => OrderStatus.Submitted,
            () => new UtcNanoseconds(1_000),
            events.Add,
            specifications: specs,
            catalog: catalog,
            clientId: clientId);

        const string sharedOrderNo = "SAME-001";
        var futOrder1 = new OrderId("ord-fut-acct1");
        var futOrder2 = new OrderId("ord-fut-acct2");
        var stockOrder = new OrderId("ord-stk-acct1");

        var spread1 = new InstrumentId("TXF202607/202608");
        var spread2 = new InstrumentId("MXF202607/202608");

        book.RememberPendingOrder(futOrder1, new ClientOrderId("FUTA1"), spread1);
        book.RememberPendingOrder(futOrder2, new ClientOrderId("FUTA2"), spread2);
        book.RememberPendingOrder(stockOrder, new ClientOrderId("STKA1"), new InstrumentId("2330"));

        router.HandleFutOptOrderResult(
            CreateSpreadOrderResult("F002000", "1111111", sharedOrderNo, "FUTA1", status: 10, price: -10d),
            isChanged: false);
        router.HandleFutOptOrderResult(
            CreateSpreadOrderResult("F002000", "2222222", sharedOrderNo, "FUTA2", status: 10, price: -20d),
            isChanged: false);
        router.HandleStockOrderResult(
            CreateStockOrderResult("9809", "3333333", sharedOrderNo, "STKA1", status: 10),
            isChanged: false);

        // Ambiguous accountless lookup across two FutOpt accounts sharing orderNo must return null.
        Assert.Null(book.ResolveOrderIdByVenueOrderId(FubonBrokerOrderChannel.FutOpt, null, sharedOrderNo));
        Assert.Equal(futOrder1, book.ResolveOrderIdByVenueOrderId(FubonBrokerOrderChannel.FutOpt, futAcct1.AccountId, sharedOrderNo));
        Assert.Equal(futOrder2, book.ResolveOrderIdByVenueOrderId(FubonBrokerOrderChannel.FutOpt, futAcct2.AccountId, sharedOrderNo));
        Assert.Equal(stockOrder, book.ResolveOrderIdByVenueOrderId(FubonBrokerOrderChannel.Stock, stockAcct.AccountId, sharedOrderNo));
        Assert.Null(book.ResolveOrderIdByVenueOrderId(FubonBrokerOrderChannel.Stock, futAcct1.AccountId, sharedOrderNo));

        events.Clear();

        // Fill without userDef for FutOpt Account 2 must route strictly to futOrder2 / spread2.
        router.HandleFutOptFill(CreateSpreadFill("F002000", "2222222", sharedOrderNo, "F2", userDef: null, filledPrice: -20d));
        var fill2 = Assert.IsType<BrokerFillReceivedIngress>(Assert.Single(events));
        Assert.Equal(futOrder2, fill2.Fill.OrderId);
        Assert.Equal(spread2, fill2.Fill.InstrumentId);

        // Fill without userDef for Stock Account must route strictly to stockOrder (never futOrder1/2).
        router.HandleStockFill(CreateStockFill("9809", "3333333", sharedOrderNo, "SF1", userDef: null));
        Assert.Equal(2, events.Count);
        var stockFill = Assert.IsType<BrokerFillReceivedIngress>(events[1]);
        Assert.Equal(stockOrder, stockFill.Fill.OrderId);
        Assert.Equal("2330", stockFill.Fill.InstrumentId.Value);

        // Fill without userDef from an unknown account sharing orderNo must be ignored.
        router.HandleFutOptFill(CreateSpreadFill("F002000", "9999999", sharedOrderNo, "F-UNK", userDef: null, filledPrice: -5d));
        Assert.Equal(2, events.Count);
    }

    [Theory]
    [InlineData(OrderSide.Unknown, OrderSide.Sell)]
    [InlineData(OrderSide.Unknown, OrderSide.Buy)]
    [InlineData(OrderSide.Buy, OrderSide.Unknown)]
    [InlineData(OrderSide.Sell, OrderSide.Unknown)]
    [InlineData(OrderSide.Buy, OrderSide.Buy)]
    [InlineData(OrderSide.Sell, OrderSide.Sell)]
    public void REQ014_AC03_ToFutOptOrder_RejectsUnknownOrSameSideSpreadLegs(OrderSide leg1Side, OrderSide leg2Side)
    {
        var stubFutOpt = CreateStubFutOpt();
        var specs = new PrefixBrokerSymbolSpecs("TXF");
        var order = CreateSpreadDomainOrder(
            "TXF202607/202608",
            "TXF202607",
            leg1Side,
            "TXF202608",
            leg2Side,
            limitPrice: -5m,
            tif: DomainTimeInForce.ImmediateOrCancel);

        Assert.Throws<InvalidOperationException>(() =>
            FubonNeoOrderCodec.ToFutOptOrder(order, stubFutOpt, specs, DayClock, allowCalendarSpreadOrders: true));
    }

    [Theory]
    [InlineData("E4F", "E4FG6", "E4FH6")]
    [InlineData("F1F", "F1FG6", "F1FH6")]
    [InlineData("G2F", "G2FG6", "G2FH6")]
    public void REQ014_AC03_ToFutOptOrder_FormatsAlphanumericTaifexProductPrefixes(
        string prefix,
        string expectedNear,
        string expectedFar)
    {
        var stubFutOpt = CreateStubFutOpt();
        var specs = new PrefixBrokerSymbolSpecs(prefix);
        var order = CreateSpreadDomainOrder(
            $"{prefix}202607/202608",
            $"{prefix}202607",
            OrderSide.Buy,
            $"{prefix}202608",
            OrderSide.Sell,
            limitPrice: -3m,
            tif: DomainTimeInForce.Day);

        var result = FubonNeoOrderCodec.ToFutOptOrder(
            order,
            stubFutOpt,
            specs,
            DayClock,
            allowCalendarSpreadOrders: true);

        Assert.Equal(expectedNear, result.symbol);
        Assert.Equal(expectedFar, result.symbol2);

        // Already-formatted contract symbols with alphanumeric prefixes must also remain intact.
        var perLegSpecs = new PerLegBrokerSymbolSpecs(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [$"{prefix}202607"] = expectedNear,
            [$"{prefix}202608"] = expectedFar,
        });
        var perLegResult = FubonNeoOrderCodec.ToFutOptOrder(
            order,
            stubFutOpt,
            perLegSpecs,
            DayClock,
            allowCalendarSpreadOrders: true);

        Assert.Equal(expectedNear, perLegResult.symbol);
        Assert.Equal(expectedFar, perLegResult.symbol2);
    }

    [Fact]
    public async Task REQ014_AC03_FubonNeoExecutionClient_BlocksLiveSpreadOrder_WhenConnectionOptionIsDefaultFalse()
    {
        var options = new FubonNeoConnectionOptions
        {
            LoginMode = FubonNeoLoginMode.Password,
            UserId = "A123456789",
            Password = "secret",
            CertPath = "/tmp/fake-cert.pfx",
            CertPassword = "cert",
        };
        Assert.False(options.EnableLiveCalendarSpreadOrders);

        using var session = new FubonNeoSession(options);
        Assert.False(session.EnableLiveCalendarSpreadOrders);

        var clientId = new BrokerClientId("fubon-1");
        var futAcct = new TradingAccountBinding
        {
            AccountId = new AccountId("acct-fut-1"),
            DisplayName = "Fubon Futures",
            ExecutionClientId = clientId,
            DataClientId = clientId,
            FubonBranchNo = "F002000",
            FubonAccountNumber = "1111111",
            FubonAccountType = "futopt",
        };
        var catalog = new FakeAccountBindingCatalog([futAcct]);
        var book = new FubonNeoOrderResultBook();
        var ingressEvents = new List<IExecutionIngressEvent>();
        var publisher = new FubonIngressPublisher(ingressEvents.Add);
        var router = new FubonNeoIngressRouter(
            publisher,
            book,
            _ => OrderStatus.PendingSubmit,
            () => new UtcNanoseconds(1_000),
            ingressEvents.Add,
            specifications: new PrefixBrokerSymbolSpecs("TXF"),
            catalog: catalog,
            clientId: clientId);
        var sdkStub = new ThrowingOnResolveSdkSession(CreateStubFutOpt());

        var client = new FubonNeoExecutionClient(
            session,
            sdkStub,
            catalog,
            clientId,
            book,
            publisher,
            router,
            ingressEvents.Add,
            specifications: new PrefixBrokerSymbolSpecs("TXF"),
            sessionKind: null,
            onRecoveryCircuitTripped: null,
            onConnected: null);

        var spreadOrder = CreateSpreadDomainOrder(
            "TXF202607/202608",
            "TXF202607",
            OrderSide.Buy,
            "TXF202608",
            OrderSide.Sell,
            limitPrice: -12m,
            tif: DomainTimeInForce.ImmediateOrCancel,
            status: OrderStatus.PendingSubmit,
            accountId: futAcct.AccountId);

        await client.SubmitOrderAsync(spreadOrder, CancellationToken.None);

        Assert.Equal(0, sdkStub.ResolveAccountCalls);
        var rejected = Assert.IsType<BrokerOrderRejectedIngress>(Assert.Single(ingressEvents));
        Assert.Equal(spreadOrder.OrderId, rejected.OrderId);
        Assert.Contains("EnableLiveCalendarSpreadOrders=true", rejected.Reason, StringComparison.Ordinal);
    }

    private static DomainOrder CreateSpreadDomainOrder(
        string spreadId,
        string leg1Id,
        OrderSide leg1Side,
        string leg2Id,
        OrderSide leg2Side,
        decimal limitPrice,
        DomainTimeInForce tif,
        OrderStatus status = OrderStatus.Submitted,
        AccountId? accountId = null)
    {
        _ = leg1Id;
        return new DomainOrder
        {
            OrderId = new OrderId("ord-sp-1"),
            ClientOrderId = new ClientOrderId("SP0001"),
            InstrumentId = new InstrumentId(spreadId),
            Side = leg1Side,
            OrderType = DomainOrderType.Limit,
            OriginalQuantity = new Quantity(1m),
            FilledQuantity = Quantity.Zero,
            LeavesQuantity = new Quantity(1m),
            ClosedQuantity = Quantity.Zero,
            LimitPrice = new Price(limitPrice),
            TimeInForce = tif,
            Status = status,
            StrategyId = new StrategyId("spread-scanner"),
            AccountId = accountId ?? new AccountId("acct-demo-1"),
            CreatedTimestamp = new UtcNanoseconds(1),
            UpdatedTimestamp = new UtcNanoseconds(1),
            SecondLeg = new OrderSpreadLeg(new InstrumentId(leg2Id), leg2Side),
        };
    }

    private static FutOptOrderResult CreateSpreadOrderResult(
        string branchNo,
        string account,
        string orderNo,
        string? userDef,
        int status,
        double price) =>
        new(
            functionType: 0,
            date: "2026/07/10",
            seqNo: "1",
            branchNo: branchNo,
            account: account,
            orderNo: orderNo,
            assetType: 1,
            market: "TAIFEX",
            marketType: FutOptMarketType.Future,
            symbol: "FITX",
            unit: 1,
            currency: "TWD",
            expiryDate: "202607",
            strikePrice: null,
            callPut: null,
            buySell: BsAction.Buy,
            symbolLeg2: "FITX",
            expiryDateLeg2: "202608",
            strikePriceLeg2: null,
            callPutLeg2: null,
            buySellLeg2: BsAction.Sell,
            priceType: FutOptPriceType.Limit,
            price: price,
            afterPrice: price,
            lot: 1,
            afterLot: 1,
            timeInForce: FubonNeo.Sdk.TimeInForce.Ioc,
            orderType: FutOptOrderType.Auto,
            status: status,
            isPreOrder: false,
            afterPriceType: FutOptPriceType.Limit,
            filledLot: 0,
            filledMoney: 0,
            beforeLot: 1,
            beforePrice: price,
            userDef: userDef,
            lastTime: "09:00:00",
            errorMessage: null,
            details: null);

    private static FutOptFilledData CreateSpreadFill(
        string branchNo,
        string account,
        string orderNo,
        string filledNo,
        string? userDef,
        double filledPrice) =>
        new(
            date: "2026/07/10",
            branchNo: branchNo,
            account: account,
            orderNo: orderNo,
            seqNo: "1",
            symbol: "FITX",
            buySell: BsAction.Buy,
            filledNo: filledNo,
            filledAvgPrice: filledPrice,
            filledLot: 1,
            filledPrice: filledPrice,
            orderType: FutOptOrderType.Auto,
            filledTime: "09:01:02",
            expiryDate: "202607",
            strikePrice: null,
            callPut: null,
            symbolLeg2: "FITX",
            expiryDateLeg2: "202608",
            strikePriceLeg2: null,
            callPutLeg2: null,
            buySellLeg2: BsAction.Sell,
            userDef: userDef);

    private static OrderResult CreateStockOrderResult(
        string branchNo,
        string account,
        string orderNo,
        string? userDef,
        int status) =>
        new(
            functionType: 0,
            date: "2026/07/10",
            seqNo: "1",
            branchNo: branchNo,
            account: account,
            orderNo: orderNo,
            assetType: 0,
            market: "TAIEX",
            marketType: MarketType.Common,
            stockNo: "2330",
            buySell: BsAction.Buy,
            priceType: PriceType.Limit,
            price: 1000,
            quantity: 1000,
            timeInForce: FubonNeo.Sdk.TimeInForce.Rod,
            orderType: FubonNeo.Sdk.OrderType.Stock,
            isPreOrder: false,
            status: status,
            afterPriceType: PriceType.Limit,
            afterPrice: 1000,
            unit: 1000,
            afterQty: 1000,
            filledQty: 0,
            filledMoney: 0,
            beforeQty: 1000,
            beforePrice: 1000,
            userDef: userDef,
            lastTime: "09:00:00",
            errorMessage: null,
            details: null);

    private static FilledData CreateStockFill(
        string branchNo,
        string account,
        string orderNo,
        string filledNo,
        string? userDef) =>
        new(
            date: "2026/07/10",
            branchNo: branchNo,
            account: account,
            orderNo: orderNo,
            seqNo: "1",
            stockNo: "2330",
            buySell: BsAction.Buy,
            filledNo: filledNo,
            filledAvgPrice: 1000,
            filledQty: 1000,
            filledPrice: 1000,
            orderType: FubonNeo.Sdk.OrderType.Stock,
            filledTime: "09:01:02",
            userDef: userDef);

    private sealed class PerLegBrokerSymbolSpecs : IInstrumentSpecificationSource
    {
        private readonly IReadOnlyDictionary<string, string> _map;

        public PerLegBrokerSymbolSpecs(IReadOnlyDictionary<string, string> map) => _map = map;

        public InstrumentSpecificationValidation ValidateOrder(
            OrderRequest request,
            TradingSessionKind sessionKind,
            bool requireVerifiedProducts) =>
            InstrumentSpecificationValidation.Accept();

        public string? TryGetBrokerOrderSymbol(InstrumentId instrumentId) =>
            _map.TryGetValue(instrumentId.Value, out var sym) ? sym : null;
    }

    private sealed class PrefixBrokerSymbolSpecs : IInstrumentSpecificationSource
    {
        private readonly string _prefix;

        public PrefixBrokerSymbolSpecs(string prefix) => _prefix = prefix;

        public InstrumentSpecificationValidation ValidateOrder(
            OrderRequest request,
            TradingSessionKind sessionKind,
            bool requireVerifiedProducts) =>
            InstrumentSpecificationValidation.Accept();

        public string? TryGetBrokerOrderSymbol(InstrumentId instrumentId) => _prefix;
    }

    private sealed class ThrowingOnResolveSdkSession : IFubonSdkSession
    {
        public ThrowingOnResolveSdkSession(FutOptFunctions futOpt) => FutOpt = futOpt;

        public int ResolveAccountCalls { get; private set; }

        public Account ResolveAccount(AccountId accountId)
        {
            ResolveAccountCalls++;
            throw new InvalidOperationException("SDK must not be called when live calendar spread gate is disabled.");
        }

        public FutOptFunctions FutOpt { get; }

        public StockFunctions Stock => throw new NotSupportedException();
    }

    private sealed class FakeAccountBindingCatalog : IAccountBindingCatalog
    {
        private List<TradingAccountBinding> _bindings;

        public FakeAccountBindingCatalog(IEnumerable<TradingAccountBinding> bindings) =>
            _bindings = bindings.ToList();

        public IReadOnlyList<TradingAccountBinding> List() => _bindings;

        public bool TryResolve(AccountId accountId, out TradingAccountBinding binding)
        {
            var match = _bindings.FirstOrDefault(b => b.AccountId == accountId);
            if (match is not null)
            {
                binding = match;
                return true;
            }

            binding = null!;
            return false;
        }

        public BrokerCapabilityDeclaration? TryGetCapabilities(BrokerClientId clientId) => null;

        public void ReplaceBindingsForClient(BrokerClientId clientId, IEnumerable<TradingAccountBinding> bindings) =>
            _bindings = _bindings
                .Where(b => b.ExecutionClientId != clientId && b.DataClientId != clientId)
                .Concat(bindings)
                .ToList();

        public void UpsertBindings(IEnumerable<TradingAccountBinding> bindings)
        {
            var map = _bindings.ToDictionary(b => b.AccountId);
            foreach (var b in bindings)
            {
                map[b.AccountId] = b;
            }

            _bindings = map.Values.ToList();
        }
    }
}
