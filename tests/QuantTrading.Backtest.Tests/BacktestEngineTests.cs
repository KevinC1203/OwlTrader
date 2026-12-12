namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest;
using QuantTrading.Backtest.Strategies;
using QuantTrading.Domain;

public sealed class BacktestEngineTests
{
    [Fact]
    public async Task Req005_Ac05_SameInputsProduceIdenticalManifest()
    {
        var ticks = new[]
        {
            Trade(1_000, 20_002),
            Trade(1_500, 20_010),
            Trade(2_000, 19_999),
        };
        var request = SampleRequest();

        BacktestEngine CreateEngine() =>
            new(
                (_, _) => Task.FromResult<IReadOnlyList<TradeTick>>(ticks),
                req => new LimitOnFirstTradeStrategy(req.Instruments[0], 20_000));

        _ = await CreateEngine().RunAsync(request, null, CancellationToken.None);

        var first = await CreateEngine().RunAsync(request, null, CancellationToken.None);
        var second = await CreateEngine().RunAsync(request, null, CancellationToken.None);

        var firstLines = ManifestLines(first.ReproducibilityManifest);
        var secondLines = ManifestLines(second.ReproducibilityManifest);
        Assert.Equal(firstLines, secondLines);
        Assert.Single(first.Fills);
        Assert.Equal(19_999m, first.Fills[0].Price.Value);
        Assert.Equal(
            new[]
            {
                "SUBMIT Limit 1",
                "ACCEPTED bt-btlimit001",
                "TRADE 1000 P=20002",
                "TRADE 1500 P=20010",
                "FILL 1@19999",
                "TRADE 2000 P=19999",
            },
            firstLines);
    }

    [Fact]
    public async Task REQ005_AC07_TickSubmitNotFilledSameTick()
    {
        var ticks = new[] { Trade(1_000, 20_000) };
        var request = SampleRequest();

        var result = await new BacktestEngine(
                (_, _) => Task.FromResult<IReadOnlyList<TradeTick>>(ticks),
                req => new LimitOnFirstTradeStrategy(req.Instruments[0], 20_000))
            .RunAsync(request, null, CancellationToken.None);

        Assert.Empty(result.Fills);
        Assert.DoesNotContain(
            ManifestLines(result.ReproducibilityManifest),
            l => l.StartsWith("FILL", StringComparison.Ordinal));
    }

    [Fact]
    public async Task REQ005_AC07_SameLimitAsTick_fillsOnNextTick()
    {
        var ticks = new[]
        {
            Trade(1_000, 20_000),
            Trade(2_000, 20_000),
        };
        var request = SampleRequest();

        var result = await new BacktestEngine(
                (_, _) => Task.FromResult<IReadOnlyList<TradeTick>>(ticks),
                req => new LimitOnFirstTradeStrategy(req.Instruments[0], 20_000))
            .RunAsync(request, null, CancellationToken.None);

        Assert.Single(result.Fills);
        Assert.Equal(20_000m, result.Fills[0].Price.Value);
    }

    private static string[] ManifestLines(string manifest) =>
        manifest.Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private static BacktestRequest SampleRequest() =>
        new()
        {
            StrategyId = new StrategyId("limit-on-first-trade"),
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

    private static TradeTick Trade(long exchangeNs, decimal price) =>
        new()
        {
            InstrumentId = new InstrumentId("TX"),
            Price = new Price(price),
            Quantity = new Quantity(1),
            EventTimestamp = new UtcNanoseconds(exchangeNs),
            ReceiveTimestamp = new UtcNanoseconds(exchangeNs + 1),
        };
}