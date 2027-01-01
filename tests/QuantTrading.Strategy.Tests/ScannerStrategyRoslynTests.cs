namespace QuantTrading.Strategy.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Domain;
using QuantTrading.Strategy.BuiltIn;
using QuantTrading.Strategy.Roslyn;

public sealed class ScannerStrategyRoslynTests
{
    private const string ValidChartStrategySource = """
        [Strategy("my-chart", "My Chart Strategy", "Sample chart strategy")]
        public sealed class MyChartStrategy : StrategyBase
        {
            [Param("Fast")]
            public int Fast { get; set; } = 5;

            protected override void OnBarUpdate()
            {
            }
        }
        """;

    private const string ValidScannerStrategySource = """
        [Strategy("my-spread", "My Spread Scanner", "Sample multi-symbol spread scanner")]
        public sealed class MySpreadScanner : ScannerStrategyBase
        {
            [Parameter("MaxSpreadWidth", "Max Spread Width", Default = 3.0, Min = 0.0, Max = 100.0, Step = 0.5)]
            public decimal MaxSpreadWidth { get; set; } = 3.0m;

            public override IReadOnlyList<ScannerColumnDefinition> DeclareColumns() =>
            [
                new ScannerColumnDefinition("spreadWidth", "Spread Width", "right"),
            ];

            public override void OnQuote(InstrumentId symbol, QuoteTick quote)
            {
                var width = quote.AskPrice.Value - quote.BidPrice.Value;
                if (width <= MaxSpreadWidth)
                {
                    Context.SetRowState(symbol, ScannerSignalState.Watching, "ok", new Dictionary<string, string>
                    {
                        ["spreadWidth"] = width.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    });
                }
            }
        }
        """;

    [Fact]
    public void REQ014_AC02_RoslynLoader_DiscoversBothChartBarAndScannerStrategiesInSameDirectory()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "MyChart.cs"), ValidChartStrategySource);
        File.WriteAllText(Path.Combine(dir.Path, "MySpread.cs"), ValidScannerStrategySource);
        var catalog = new StrategyCatalog(new RoslynStrategyLoader(dir.Path));
        catalog.Refresh();

        Assert.Contains(catalog.EntriesByKind(StrategyKind.ChartBar), e => e.Id == "my-chart");
        Assert.Contains(catalog.EntriesByKind(StrategyKind.ChartBar), e => e.Id == "sma-cross");
        Assert.DoesNotContain(catalog.EntriesByKind(StrategyKind.ChartBar), e => e.Id == "my-spread");
        Assert.DoesNotContain(catalog.EntriesByKind(StrategyKind.ChartBar), e => e.Id == "calendar-spread-scanner");

        Assert.Contains(catalog.EntriesByKind(StrategyKind.MultiSymbolScanner), e => e.Id == "my-spread");
        Assert.Contains(catalog.EntriesByKind(StrategyKind.MultiSymbolScanner), e => e.Id == "calendar-spread-scanner");
        Assert.DoesNotContain(catalog.EntriesByKind(StrategyKind.MultiSymbolScanner), e => e.Id == "my-chart");
        Assert.DoesNotContain(catalog.EntriesByKind(StrategyKind.MultiSymbolScanner), e => e.Id == "sma-cross");

        Assert.Null(catalog.Create("my-spread", new Dictionary<string, string>()));
        Assert.Null(catalog.CreateScanner("my-chart", new Dictionary<string, string>()));

        var chartInstance = catalog.Create("my-chart", new Dictionary<string, string> { ["Fast"] = "8" });
        Assert.NotNull(chartInstance);

        var instance = catalog.CreateScanner("my-spread", new Dictionary<string, string> { ["MaxSpreadWidth"] = "2.5" });
        Assert.NotNull(instance);
        Assert.NotEmpty(instance!.DeclareColumns());

        var widthProp = instance.GetType().GetProperty("MaxSpreadWidth");
        Assert.NotNull(widthProp);
        Assert.Equal(2.5m, widthProp!.GetValue(instance));
    }

    [Fact]
    public void REQ014_AC02_BrokenScannerScript_ReturnsDiagnosticsWithoutBreakingOtherScripts()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "GoodSpread.cs"), ValidScannerStrategySource);
        File.WriteAllText(Path.Combine(dir.Path, "Broken.cs"), "public class Broken : ScannerStrategyBase { this is invalid syntax }");
        var loader = new RoslynStrategyLoader(dir.Path);

        var compileResult = loader.CompileFile(Path.Combine(dir.Path, "Broken.cs"));
        Assert.False(compileResult.Success);
        Assert.NotEmpty(compileResult.Diagnostics);

        var loaded = loader.LoadAllFromDirectory();
        Assert.Contains(loaded, t => t.StrategyId == "my-spread" && t.Kind == StrategyKind.MultiSymbolScanner);
    }

    [Fact]
    public void REQ014_AC02_BuiltInCalendarSpreadScannerStrategy_TriggersAndDeclaresColumns()
    {
        var strategy = new CalendarSpreadScannerStrategy();
        strategy.BindParameters(new Dictionary<string, string> { ["EntryBidThreshold"] = "-10", ["OrderLots"] = "1" });
        Assert.Contains(strategy.DeclareColumns(), c => c.Key == "spreadWidth");

        var symbol = new InstrumentId("TX01/02");
        var context = new FakeScannerStrategyContext([symbol]);
        strategy.OnStart(context);

        var quote = new QuoteTick
        {
            InstrumentId = symbol,
            BidPrice = new Price(-12m),
            AskPrice = new Price(-11m),
            BidSize = new Quantity(5m),
            AskSize = new Quantity(8m),
            EventTimestamp = new UtcNanoseconds(1_000_000_000L),
            ReceiveTimestamp = new UtcNanoseconds(1_000_000_100L),
        };

        strategy.OnQuote(symbol, quote);

        var order = Assert.Single(context.SubmittedSpreadOrders);
        Assert.Equal(symbol, order.SpreadId);
        Assert.Equal(OrderSide.Buy, order.Side);
        Assert.Equal(-11m, order.Price);
        Assert.Equal(1, order.Quantity);
        Assert.Equal(TimeInForce.ImmediateOrCancel, order.TimeInForce);

        var row = Assert.Single(context.RowStates);
        Assert.Equal(symbol, row.Symbol);
        Assert.Equal(ScannerSignalState.Triggered, row.State);
        Assert.NotNull(row.CustomColumns);
        Assert.Equal("1", row.CustomColumns!["spreadWidth"]);
    }

    [Fact]
    public void REQ014_AC02_BuiltInCalendarSpreadScannerStrategy_RespectsMaxSpreadWidthAndExitsAtThreshold()
    {
        var catalog = new StrategyCatalog();
        var strategy = Assert.IsType<CalendarSpreadScannerStrategy>(
            catalog.CreateScanner(
                "calendar-spread-scanner",
                new Dictionary<string, string>
                {
                    ["EntryBidThreshold"] = "-10",
                    ["ExitAskThreshold"] = "-5",
                    ["MaxSpreadWidth"] = "2",
                    ["OrderLots"] = "2",
                    ["MaxOpenSymbols"] = "3",
                }));

        var symbol = new InstrumentId("MX01/02");
        var context = new FakeScannerStrategyContext([symbol]);
        strategy.OnStart(context);

        // Spread width is 5 (-11 - -16), exceeding MaxSpreadWidth = 2 -> must NOT trigger.
        strategy.OnQuote(symbol, new QuoteTick
        {
            InstrumentId = symbol,
            BidPrice = new Price(-16m),
            AskPrice = new Price(-11m),
            BidSize = new Quantity(4m),
            AskSize = new Quantity(4m),
            EventTimestamp = new UtcNanoseconds(1_000_000_000L),
            ReceiveTimestamp = new UtcNanoseconds(1_000_000_100L),
        });

        Assert.Empty(context.SubmittedSpreadOrders);

        // Now simulate holding +2 contracts and BidPrice (-4) >= ExitAskThreshold (-5) with width 1 <= 2.
        context.SetPosition(symbol, new ScannerSymbolPosition(2, -11m, 0m, 14m));
        strategy.OnQuote(symbol, new QuoteTick
        {
            InstrumentId = symbol,
            BidPrice = new Price(-4m),
            AskPrice = new Price(-3m),
            BidSize = new Quantity(6m),
            AskSize = new Quantity(6m),
            EventTimestamp = new UtcNanoseconds(2_000_000_000L),
            ReceiveTimestamp = new UtcNanoseconds(2_000_000_100L),
        });

        var exitOrder = Assert.Single(context.SubmittedSpreadOrders);
        Assert.Equal(symbol, exitOrder.SpreadId);
        Assert.Equal(OrderSide.Sell, exitOrder.Side);
        Assert.Equal(-4m, exitOrder.Price);
        Assert.Equal(2, exitOrder.Quantity);
        Assert.Equal(TimeInForce.ImmediateOrCancel, exitOrder.TimeInForce);
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"owl-scanner-roslyn-{Guid.NewGuid():N}");

        public TempDir() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }

    private sealed record SubmittedSpreadOrder(
        InstrumentId SpreadId,
        OrderSide Side,
        decimal Price,
        int Quantity,
        TimeInForce TimeInForce,
        string? Tag);

    private sealed record RecordedRowState(
        InstrumentId Symbol,
        ScannerSignalState State,
        string? Reason,
        IReadOnlyDictionary<string, string>? CustomColumns);

    private sealed class FakeScannerStrategyContext : IScannerStrategyContext
    {
        private readonly Dictionary<InstrumentId, ScannerSymbolPosition> _positions = new();
        private readonly Dictionary<InstrumentId, List<Order>> _workingOrders = new();
        private int _orderCounter;

        public FakeScannerStrategyContext(IReadOnlyList<InstrumentId> universe)
        {
            Universe = universe;
            Clock = new FakeClock();
        }

        public IReadOnlyList<InstrumentId> Universe { get; }

        public IClock Clock { get; }

        public List<SubmittedSpreadOrder> SubmittedSpreadOrders { get; } = [];

        public List<RecordedRowState> RowStates { get; } = [];

        public List<(StrategyLogLevel Level, string Message)> Logs { get; } = [];

        public void SetPosition(InstrumentId symbol, ScannerSymbolPosition position) =>
            _positions[symbol] = position;

        public QuoteTick? GetLatestQuote(InstrumentId symbol) => null;

        public TradeTick? GetLatestTrade(InstrumentId symbol) => null;

        public ScannerSymbolPosition GetPosition(InstrumentId symbol) =>
            _positions.TryGetValue(symbol, out var pos) ? pos : new ScannerSymbolPosition(0, 0m, 0m, 0m);

        public IReadOnlyList<Order> GetWorkingOrders(InstrumentId symbol) =>
            _workingOrders.TryGetValue(symbol, out var orders) ? orders : [];

        public string SubmitSpreadLimitOrder(
            InstrumentId spreadId,
            OrderSide side,
            decimal price,
            int quantity,
            TimeInForce tif = TimeInForce.ImmediateOrCancel,
            string? tag = null)
        {
            SubmittedSpreadOrders.Add(new SubmittedSpreadOrder(spreadId, side, price, quantity, tif, tag));
            return $"spread-{++_orderCounter}";
        }

        public string SubmitSingleLimitOrder(
            InstrumentId symbol,
            OrderSide side,
            decimal price,
            int quantity,
            TimeInForce tif = TimeInForce.Day,
            string? tag = null) =>
            $"single-{++_orderCounter}";

        public void CancelOrder(string clientOrderId)
        {
        }

        public void SetRowState(
            InstrumentId symbol,
            ScannerSignalState state,
            string? reason,
            IReadOnlyDictionary<string, string>? customColumns = null)
        {
            RowStates.Add(new RecordedRowState(symbol, state, reason, customColumns));
        }

        public void Log(StrategyLogLevel level, string message) => Logs.Add((level, message));
    }

    private sealed class FakeClock : IClock
    {
        public long UtcNowNs => 1_700_000_000_000_000_000L;

        public DateTimeOffset UtcNow => DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000L);

        public Guid Schedule(long timestampNs, Action callback) => Guid.NewGuid();

        public bool Cancel(Guid timerId) => true;
    }
}
