namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest;
using QuantTrading.Backtest.Strategies;
using QuantTrading.Domain;

public sealed class BacktestEngineTests
{
    [Fact]
    public async Task Req005_Ac05_SameInputsProduceIdenticalManifest()
    {
        var bars = new[]
        {
            Bar(1, 20_000, 20_005, 19_995, 20_002),
            Bar(2, 20_010, 20_010, 19_999, 20_000),
            Bar(3, 20_000, 20_002, 19_998, 20_001),
        };
        var request = SampleRequest();

        BacktestEngine CreateEngine() =>
            new(
                (_, _) => Task.FromResult<IReadOnlyList<Bar>>(bars),
                req => new LimitOnFirstBarStrategy(req.Instruments[0], 20_000));

        // Discard one run to avoid first-process event-loop startup races on CI.
        _ = await CreateEngine().RunAsync(request, null, CancellationToken.None);

        var first = await CreateEngine().RunAsync(request, null, CancellationToken.None);
        var second = await CreateEngine().RunAsync(request, null, CancellationToken.None);

        var firstLines = ManifestLines(first.ReproducibilityManifest);
        var secondLines = ManifestLines(second.ReproducibilityManifest);
        Assert.Equal(firstLines, secondLines);
        Assert.Single(first.Fills);
        Assert.Equal(20_000m, first.Fills[0].Price.Value);
        Assert.Equal(
            new[]
            {
                "SUBMIT Limit 1",
                "ACCEPTED bt-btlimit001",
                "BAR 1000 C=20002",
                "FILL 1@20000",
                "BAR 2000 C=20000",
                "BAR 3000 C=20001",
            },
            firstLines);
    }

    private static string[] ManifestLines(string manifest) =>
        manifest.Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private static BacktestRequest SampleRequest() =>
        new()
        {
            StrategyId = new StrategyId("limit-next-bar"),
            StrategyParameters = new Dictionary<string, string> { ["limit"] = "20000" },
            Instruments = [new InstrumentId("TX")],
            BarTypes = [new BarType("1m")],
            StartInclusive = new UtcNanoseconds(0),
            EndExclusive = new UtcNanoseconds(10_000),
            InitialCapital = new Money(1_000_000),
            AccountCurrency = "TWD",
            FeeModelConfiguration = "fees=0",
            SlippageModelConfiguration = "slippage=0",
            FillModelConfiguration = "slippage=0",
            DataManifestVersion = "test",
        };

    private static Bar Bar(int index, decimal open, decimal high, decimal low, decimal close) =>
        new()
        {
            InstrumentId = new InstrumentId("TX"),
            BarType = new BarType("1m"),
            Open = new Price(open),
            High = new Price(high),
            Low = new Price(low),
            Close = new Price(close),
            Volume = new Quantity(1),
            StartTimestamp = new UtcNanoseconds(index * 1_000L),
            EndTimestamp = new UtcNanoseconds(index * 1_000L + 999),
            IsClosed = true,
            Source = "test",
        };
}