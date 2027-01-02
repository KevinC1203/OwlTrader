namespace QuantTrading.Charts;

using System.Text.Json;
using QuantTrading.Strategy;
using QuantTrading.Strategy.Roslyn;

public sealed record ChartStrategyScriptTemplateDto(
    string Kind,
    string SuggestedFileName,
    string Label,
    string Source);

public sealed class ChartStrategyScriptService
{
    private const string ChartBarStarterTemplate =
        """
        [Strategy("custom-chart-strategy", "自訂線圖策略", "單商品 K 棒均線交叉起始範本")]
        public sealed class CustomChartStrategy : StrategyBase
        {
            [Param("快線週期")] public int FastLength { get; set; } = 9;
            [Param("慢線週期")] public int SlowLength { get; set; } = 26;
            [Param("下單口數")] public int OrderQty { get; set; } = 1;

            public override int MaxBarsBack => System.Math.Max(FastLength, SlowLength) + 5;

            protected override void OnBarUpdate()
            {
                if (FastLength >= SlowLength || Data1.Count < SlowLength + 2)
                {
                    return;
                }

                var fast = EMA(Close, FastLength);
                var slow = EMA(Close, SlowLength);
                if (CrossOver(fast, slow))
                {
                    Buy(OrderQty);
                }
                else if (CrossUnder(fast, slow))
                {
                    SellShort(OrderQty);
                }
            }
        }
        """;

    private const string MultiSymbolScannerStarterTemplate =
        """
        [Strategy("custom-spread-scanner", "自訂跨月價差掃描策略", "多標的即時五檔盤口掃描起始範本")]
        public sealed class CustomSpreadScannerStrategy : ScannerStrategyBase
        {
            private static readonly IReadOnlyList<ScannerColumnDefinition> Columns =
            [
                new ScannerColumnDefinition("spreadWidth", "點差", "right"),
                new ScannerColumnDefinition("midPrice", "中價", "right"),
            ];

            [Parameter("EntryAskThreshold", "進場賣一門檻", Default = -10, Min = -1000, Max = 1000, Step = 0.5)]
            public decimal EntryAskThreshold { get; set; } = -10m;

            [Parameter("MaxSpreadWidth", "最大點差", Default = 5, Min = 0, Max = 1000, Step = 0.5)]
            public decimal MaxSpreadWidth { get; set; } = 5m;

            [Parameter("OrderLots", "每筆口數", Default = 1, Min = 1, Max = 50, Step = 1)]
            public int OrderLots { get; set; } = 1;

            public override IReadOnlyList<ScannerColumnDefinition> DeclareColumns() => Columns;

            public override void OnStart(IScannerStrategyContext context)
            {
                base.OnStart(context);
                Context.Log(StrategyLogLevel.Information, "CustomSpreadScannerStrategy started.");
            }

            public override void OnQuote(InstrumentId symbol, QuoteTick quote)
            {
                if (!HasContext || quote.BidSize.Value <= 0m || quote.AskSize.Value <= 0m)
                {
                    return;
                }

                var bid = quote.BidPrice.Value;
                var ask = quote.AskPrice.Value;
                var width = ask - bid;
                var mid = (bid + ask) / 2m;
                var metrics = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["spreadWidth"] = width.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture),
                    ["midPrice"] = mid.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture),
                };

                var pos = Context.GetPosition(symbol);
                if (pos.NetQuantity == 0 && width >= 0m && width <= MaxSpreadWidth && ask <= EntryAskThreshold)
                {
                    Context.SubmitSpreadLimitOrder(symbol, OrderSide.Buy, ask, OrderLots, TimeInForce.ImmediateOrCancel, "entry");
                    Context.SetRowState(symbol, ScannerSignalState.Triggered, "Ask 觸發進場門檻", metrics);
                    return;
                }

                Context.SetRowState(
                    symbol,
                    pos.NetQuantity != 0 ? ScannerSignalState.InPosition : ScannerSignalState.Watching,
                    pos.NetQuantity != 0 ? "持倉中" : "監控中",
                    metrics);
            }
        }
        """;

    private readonly RoslynStrategyLoader _loader;
    private readonly StrategyCatalog _catalog;

    public ChartStrategyScriptService(string strategiesDirectory, StrategyCatalog catalog)
    {
        _loader = new RoslynStrategyLoader(strategiesDirectory);
        _catalog = catalog;
    }

    public static ChartStrategyScriptTemplateDto GetTemplate(string? kind)
    {
        var normalized = string.IsNullOrWhiteSpace(kind) ? "chartBar" : kind.Trim();
        if (string.Equals(normalized, "chartBar", StringComparison.OrdinalIgnoreCase))
        {
            return new ChartStrategyScriptTemplateDto(
                Kind: "chartBar",
                SuggestedFileName: "CustomChartStrategy.cs",
                Label: "單商品線圖策略 (StrategyBase)",
                Source: ChartBarStarterTemplate);
        }

        if (string.Equals(normalized, "multiSymbolScanner", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "scanner", StringComparison.OrdinalIgnoreCase))
        {
            return new ChartStrategyScriptTemplateDto(
                Kind: "multiSymbolScanner",
                SuggestedFileName: "CustomSpreadScannerStrategy.cs",
                Label: "多標的即時掃描策略 (ScannerStrategyBase)",
                Source: MultiSymbolScannerStarterTemplate);
        }

        throw new ArgumentException(
            $"Unsupported strategy script template kind '{kind}'. Expected 'chartBar' or 'multiSymbolScanner'.",
            nameof(kind));
    }

    public object ListScripts() => new { scripts = _loader.ListScripts() };

    public object ReadScript(string fileName) =>
        new { fileName = Path.GetFileName(fileName), source = _loader.ReadSource(fileName) };

    public object SaveScript(string fileName, string source)
    {
        var result = _loader.SaveAndCompile(fileName, source);
        _catalog.Refresh();
        return ToResponse(result);
    }

    public object CompilePaste(string fileName, string source)
    {
        var result = _loader.CompileSource(fileName, source);
        _catalog.Refresh();
        return ToResponse(result);
    }

    public async Task<object> UploadAsync(string fileName, Stream body, CancellationToken cancellationToken)
    {
        _loader.EnsureDirectory();
        var path = Path.Combine(_loader.StrategiesDirectory, Path.GetFileName(fileName));
        await using (var fs = File.Create(path))
        {
            await body.CopyToAsync(fs, cancellationToken).ConfigureAwait(false);
        }

        var result = _loader.CompileFile(path);
        _catalog.Refresh();
        return ToResponse(result);
    }

    public object Delete(string fileName)
    {
        var deleted = _loader.DeleteScript(fileName);
        _catalog.Refresh();
        return new { deleted };
    }

    private static object ToResponse(RoslynStrategyLoadResult result) =>
        new
        {
            success = result.Success,
            diagnostics = result.Diagnostics.Select(d => new
            {
                fileName = d.FileName,
                line = d.Line,
                column = d.Column,
                message = d.Message,
                severity = d.Severity,
            }),
            strategies = result.Types.Select(t => new
            {
                id = t.StrategyId,
                displayName = t.DisplayName,
                file = t.SourceFile,
                kind = t.Kind.ToString(),
            }),
        };
}