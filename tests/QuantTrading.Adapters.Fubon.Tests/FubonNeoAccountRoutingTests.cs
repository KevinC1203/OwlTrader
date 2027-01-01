using FubonNeo.Sdk;
using QuantTrading.Abstractions;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;
using DomainOrder = QuantTrading.Domain.Order;
using DomainOrderType = QuantTrading.Domain.OrderType;
using DomainTimeInForce = QuantTrading.Domain.TimeInForce;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonNeoAccountRoutingTests
{
    private static readonly string InstrumentsPath = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "config", "instruments.taifex.json"));

    [Theory]
    [InlineData("futopt")]
    [InlineData("FUTOPT")]
    [InlineData("F")]
    [InlineData("f")]
    [InlineData("future")]
    [InlineData("FUTURE")]
    [InlineData("option")]
    [InlineData("Option")]
    public void REQ011_FubonNeoAccountKey_NormalizesFutOptAliases(string rawType)
    {
        var sdkAccount = new Account("Alice", " F002000 ", " 1234567 ", $" {rawType} ");
        var fromSdk = FubonNeoAccountKey.FromSdkAccount(sdkAccount);
        var fromPayload = FubonNeoAccountKey.FromPayload("F002000", "1234567", rawType);

        Assert.Equal("F002000", fromSdk.BranchNo);
        Assert.Equal("1234567", fromSdk.AccountNumber);
        Assert.Equal("futopt", fromSdk.AccountType);
        Assert.Equal(fromSdk, fromPayload);
        Assert.True(fromSdk.Matches(sdkAccount));
    }

    [Theory]
    [InlineData("stock")]
    [InlineData("STOCK")]
    [InlineData("s")]
    [InlineData("S")]
    public void REQ011_FubonNeoAccountKey_NormalizesStockAliases(string rawType)
    {
        var sdkAccount = new Account("Alice", "9809", "7654321", rawType);
        var fromSdk = FubonNeoAccountKey.FromSdkAccount(sdkAccount);

        Assert.Equal("9809", fromSdk.BranchNo);
        Assert.Equal("7654321", fromSdk.AccountNumber);
        Assert.Equal("stock", fromSdk.AccountType);
        Assert.True(fromSdk.Matches(sdkAccount));
    }

    [Fact]
    public void REQ011_FubonNeoAccountKey_SdkAccountAndBindingKeyEquality()
    {
        var futSdk = new Account("Alice", "F002000", "1234567", "F");
        var stockSdk = new Account("Alice", "9809", "1234567", "stock");

        var futBinding = CreateBinding("fubon-1-fut", "fubon-1", "F002000", "1234567", "futopt");
        var stockBinding = CreateBinding("fubon-1-stk", "fubon-1", "9809", "1234567", "stock");

        var futSdkKey = FubonNeoAccountKey.FromSdkAccount(futSdk);
        var futBindingKey = FubonNeoAccountKey.TryFromBinding(futBinding);
        var stockSdkKey = FubonNeoAccountKey.FromSdkAccount(stockSdk);
        var stockBindingKey = FubonNeoAccountKey.TryFromBinding(stockBinding);

        Assert.NotNull(futBindingKey);
        Assert.NotNull(stockBindingKey);
        Assert.Equal(futSdkKey, futBindingKey.Value);
        Assert.Equal(futSdkKey.GetHashCode(), futBindingKey.Value.GetHashCode());
        Assert.True(futBindingKey.Value.Matches(futSdk));

        Assert.Equal(stockSdkKey, stockBindingKey.Value);
        Assert.Equal(stockSdkKey.GetHashCode(), stockBindingKey.Value.GetHashCode());
        Assert.True(stockBindingKey.Value.Matches(stockSdk));

        Assert.NotEqual(futSdkKey, stockSdkKey);
        Assert.False(futBindingKey.Value.Matches(stockSdk));
    }

    [Fact]
    public void REQ011_ResolveSdkAccount_MatchesNormalizedKeyFromCatalog()
    {
        using var session = CreateFakeSession();
        var futSdk = new Account("Alice", "F002000", "1111111", "F");
        var stockSdk = new Account("Alice", "9809", "2222222", "stock");
        session.ApplyDiscoveredAccountsForTests([futSdk, stockSdk]);

        var futBinding = CreateBinding("fubon-1-fut", "fubon-1", "F002000", "1111111", "futopt");
        var stockBinding = CreateBinding("fubon-1-stk", "fubon-1", "9809", "2222222", "stock");
        var catalog = new FakeAccountBindingCatalog([futBinding, stockBinding]);

        var resolvedFut = session.ResolveSdkAccount(futBinding.AccountId, catalog);
        var resolvedStock = session.ResolveSdkAccount(stockBinding.AccountId, catalog);

        Assert.Same(futSdk, resolvedFut);
        Assert.Same(stockSdk, resolvedStock);
    }

    [Fact]
    public void REQ011_ResolveSdkAccount_ThrowsOnMismatchOrUnknownAccount()
    {
        using var session = CreateFakeSession();
        var futSdk = new Account("Alice", "F002000", "1111111", "F");
        session.ApplyDiscoveredAccountsForTests([futSdk]);

        var wrongNumberBinding = CreateBinding("fubon-1-wrong", "fubon-1", "F002000", "9999999", "futopt");
        var wrongTypeBinding = CreateBinding("fubon-1-wrong-type", "fubon-1", "F002000", "1111111", "stock");
        var catalog = new FakeAccountBindingCatalog([wrongNumberBinding, wrongTypeBinding]);

        Assert.Throws<InvalidOperationException>(() => session.ResolveSdkAccount(wrongNumberBinding.AccountId, catalog));
        Assert.Throws<InvalidOperationException>(() => session.ResolveSdkAccount(wrongTypeBinding.AccountId, catalog));
        Assert.Throws<InvalidOperationException>(() => session.ResolveSdkAccount(new AccountId("missing"), catalog));
    }

    [Fact]
    public void REQ011_FubonNeoIngressRouter_RoutesFutOptAndStockByPayloadBranchAndAccount()
    {
        var clientId = new BrokerClientId("fubon-1");
        var futAcct1 = CreateBinding("fubon-1-fut-1", "fubon-1", "F002000", "1111111", "futopt");
        var futAcct2 = CreateBinding("fubon-1-fut-2", "fubon-1", "F002000", "2222222", "futopt");
        var stockAcct = CreateBinding("fubon-1-stk-1", "fubon-1", "9809", "3333333", "stock");
        var catalog = new FakeAccountBindingCatalog([futAcct1, futAcct2, stockAcct]);

        var events = new List<IExecutionIngressEvent>();
        var book = new FubonNeoOrderResultBook();
        var publisher = new FubonIngressPublisher(events.Add);
        var specs = TaifexInstrumentSpecificationSource.LoadFromFile(InstrumentsPath);
        var router = new FubonNeoIngressRouter(
            publisher,
            book,
            _ => OrderStatus.PendingSubmit,
            () => new UtcNanoseconds(1_000),
            events.Add,
            specifications: specs,
            catalog: catalog,
            clientId: clientId);

        var futOrderId = new OrderId("ord-fut-2");
        var futClientOrderId = new ClientOrderId("FUT00002");
        book.RememberPendingOrder(futOrderId, futClientOrderId);

        router.HandleFutOptOrderResult(
            CreateFutOptOrderResult("F002000", "2222222", "FUT00002", status: 10),
            isChanged: false);

        Assert.Equal(futAcct2.AccountId, book.ResolveAccountId(futOrderId));
        Assert.Single(events);

        router.HandleFutOptFill(CreateFutOptFill("F002000", "2222222", "FUT00002"));
        Assert.Equal(2, events.Count);
        var futFill = Assert.IsType<BrokerFillReceivedIngress>(events[1]);
        Assert.Equal(futOrderId, futFill.Fill.OrderId);
        Assert.Equal("TX-202612", futFill.Fill.InstrumentId.Value);

        var stockOrderId = new OrderId("ord-stk-1");
        var stockClientOrderId = new ClientOrderId("STK00001");
        book.RememberPendingOrder(stockOrderId, stockClientOrderId);

        router.HandleStockOrderResult(
            CreateStockOrderResult("9809", "3333333", "STK00001", status: 10),
            isChanged: false);

        Assert.Equal(stockAcct.AccountId, book.ResolveAccountId(stockOrderId));
        Assert.Equal(3, events.Count);

        router.HandleStockFill(CreateStockFill("9809", "3333333", "STK00001"));
        Assert.Equal(4, events.Count);
        var stockFill = Assert.IsType<BrokerFillReceivedIngress>(events[3]);
        Assert.Equal(stockOrderId, stockFill.Fill.OrderId);
        Assert.Equal("2330", stockFill.Fill.InstrumentId.Value);
    }

    [Fact]
    public void REQ011_FubonNeoIngressRouter_SkipsUnknownOrOtherClientAccountPayload()
    {
        var clientId = new BrokerClientId("fubon-1");
        var knownFut = CreateBinding("fubon-1-fut-1", "fubon-1", "F002000", "1111111", "futopt");
        var otherClientFut = CreateBinding("fubon-2-fut-1", "fubon-2", "F002000", "8888888", "futopt");
        var catalog = new FakeAccountBindingCatalog([knownFut, otherClientFut]);

        var events = new List<IExecutionIngressEvent>();
        var book = new FubonNeoOrderResultBook();
        var publisher = new FubonIngressPublisher(events.Add);
        var specs = TaifexInstrumentSpecificationSource.LoadFromFile(InstrumentsPath);
        var router = new FubonNeoIngressRouter(
            publisher,
            book,
            _ => OrderStatus.PendingSubmit,
            () => new UtcNanoseconds(1_000),
            events.Add,
            specifications: specs,
            catalog: catalog,
            clientId: clientId);

        var orderId = new OrderId("ord-unk");
        var clientOrderId = new ClientOrderId("UNK00001");
        book.RememberPendingOrder(orderId, clientOrderId);

        // Unknown account
        router.HandleFutOptOrderResult(CreateFutOptOrderResult("F002000", "9999999", "UNK00001", status: 10), false);
        router.HandleFutOptFill(CreateFutOptFill("F002000", "9999999", "UNK00001"));

        // Account belonging to a different broker client
        router.HandleFutOptOrderResult(CreateFutOptOrderResult("F002000", "8888888", "UNK00001", status: 10), false);
        router.HandleFutOptFill(CreateFutOptFill("F002000", "8888888", "UNK00001"));

        // Stock callback with futopt-only branch+account
        router.HandleStockOrderResult(CreateStockOrderResult("F002000", "1111111", "UNK00001", status: 10), false);
        router.HandleStockFill(CreateStockFill("F002000", "1111111", "UNK00001"));

        Assert.Empty(events);
        Assert.Null(book.ResolveAccountId(orderId));
    }

    [Fact]
    public void REQ000_FubonNeoOrderCodec_MissingBrokerOrderSymbol_ThrowsClearError()
    {
        var specs = TaifexInstrumentSpecificationSource.LoadFromFile(InstrumentsPath);
        var order = new DomainOrder
        {
            OrderId = new OrderId("1"),
            ClientOrderId = new ClientOrderId("M1"),
            InstrumentId = new InstrumentId("TX-202612"),
            Side = OrderSide.Buy,
            OrderType = DomainOrderType.Limit,
            OriginalQuantity = new Quantity(1m),
            FilledQuantity = Quantity.Zero,
            LeavesQuantity = new Quantity(1m),
            ClosedQuantity = Quantity.Zero,
            LimitPrice = new Price(21000m),
            TimeInForce = DomainTimeInForce.Day,
            Status = OrderStatus.Submitted,
            StrategyId = new StrategyId("manual"),
            AccountId = new AccountId("fubon-1-fut"),
            CreatedTimestamp = new UtcNanoseconds(1),
            UpdatedTimestamp = new UtcNanoseconds(1),
        };
        var futOpt = new FutOptFunctions(IntPtr.Zero);
        GC.SuppressFinalize(futOpt);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            FubonNeoOrderCodec.ToFutOptOrder(
                order,
                futOpt,
                specs,
                () => new DateTime(2026, 12, 10, 10, 0, 0)));

        Assert.Contains("brokerSymbols.order", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static FubonNeoSession CreateFakeSession() =>
        new(new FubonNeoConnectionOptions
        {
            LoginMode = FubonNeoLoginMode.Password,
            UserId = "A123456789",
            Password = "secret",
            CertPath = "/tmp/fake-cert.pfx",
            CertPassword = "cert",
        });

    private static TradingAccountBinding CreateBinding(
        string accountId,
        string clientId,
        string branchNo,
        string accountNumber,
        string accountType) =>
        new()
        {
            AccountId = new AccountId(accountId),
            DisplayName = accountId,
            ExecutionClientId = new BrokerClientId(clientId),
            DataClientId = new BrokerClientId(clientId),
            FubonBranchNo = branchNo,
            FubonAccountNumber = accountNumber,
            FubonAccountType = accountType,
        };

    private static FutOptOrderResult CreateFutOptOrderResult(
        string branchNo,
        string account,
        string userDef,
        int status) =>
        new(
            functionType: 0,
            date: "2026/12/10",
            seqNo: "1",
            branchNo: branchNo,
            account: account,
            orderNo: "ORD1",
            assetType: 1,
            market: "TAIFEX",
            marketType: FutOptMarketType.Future,
            symbol: "FITX",
            unit: 1,
            currency: "TWD",
            expiryDate: "202612",
            strikePrice: null,
            callPut: null,
            buySell: BsAction.Buy,
            symbolLeg2: null,
            expiryDateLeg2: null,
            strikePriceLeg2: null,
            callPutLeg2: null,
            buySellLeg2: null,
            priceType: FutOptPriceType.Limit,
            price: 21000,
            afterPrice: 21000,
            lot: 1,
            afterLot: 1,
            timeInForce: FubonNeo.Sdk.TimeInForce.Rod,
            orderType: FutOptOrderType.Auto,
            status: status,
            isPreOrder: false,
            afterPriceType: FutOptPriceType.Limit,
            filledLot: 0,
            filledMoney: 0,
            beforeLot: 1,
            beforePrice: 21000,
            userDef: userDef,
            lastTime: "09:00:00",
            errorMessage: null,
            details: null);

    private static OrderResult CreateStockOrderResult(
        string branchNo,
        string account,
        string userDef,
        int status) =>
        new(
            functionType: 0,
            date: "2026/12/10",
            seqNo: "1",
            branchNo: branchNo,
            account: account,
            orderNo: "STK1",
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

    private static FutOptFilledData CreateFutOptFill(string branchNo, string account, string userDef) =>
        new(
            date: "2026/12/10",
            branchNo: branchNo,
            account: account,
            orderNo: "ORD1",
            seqNo: "1",
            symbol: "FITX",
            buySell: BsAction.Buy,
            filledNo: "F1",
            filledAvgPrice: 21000,
            filledLot: 1,
            filledPrice: 21000,
            orderType: FutOptOrderType.Auto,
            filledTime: "09:01:02",
            expiryDate: "202612",
            strikePrice: null,
            callPut: null,
            symbolLeg2: null,
            expiryDateLeg2: null,
            strikePriceLeg2: null,
            callPutLeg2: null,
            buySellLeg2: null,
            userDef: userDef);

    private static FilledData CreateStockFill(string branchNo, string account, string userDef) =>
        new(
            date: "2026/12/10",
            branchNo: branchNo,
            account: account,
            orderNo: "STK1",
            seqNo: "1",
            stockNo: "2330",
            buySell: BsAction.Buy,
            filledNo: "SF1",
            filledAvgPrice: 1000,
            filledQty: 1000,
            filledPrice: 1000,
            orderType: FubonNeo.Sdk.OrderType.Stock,
            filledTime: "09:01:02",
            userDef: userDef);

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

        public void ReplaceBindingsForClient(BrokerClientId clientId, IEnumerable<TradingAccountBinding> bindings)
        {
            _bindings = _bindings
                .Where(b => b.ExecutionClientId != clientId && b.DataClientId != clientId)
                .Concat(bindings)
                .ToList();
        }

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
