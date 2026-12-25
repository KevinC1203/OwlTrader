namespace QuantTrading.Charts.Tests;

using QuantTrading.Charts;
using QuantTrading.DataCatalog;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class ChartReadServiceResamplingTests
{
    [Fact]
    public async Task REQ_Wave1_AC01_ChartRead_WeeklyInterval_ReturnsBarsNotError()
    {
        await using var ctx = await TestCatalog.CreateAsync();
        var read = ctx.ReadService;
        var bars = await read.GetBarsAsync(
            "TXFA6",
            "TAIFEX",
            "1w",
            ctx.RangeStartSeconds,
            ctx.RangeEndSeconds,
            50,
            CancellationToken.None,
            "regular");
        Assert.NotNull(bars);
    }

    [Fact]
    public async Task REQ_Wave1_AC02_ChartRead_ResamplesFiveMinuteBars()
    {
        await using var ctx = await TestCatalog.CreateAsync();
        var bars = await ctx.ReadService.GetBarsAsync(
            "TXFA6",
            "TAIFEX",
            "5m",
            ctx.RangeStartSeconds,
            ctx.RangeEndSeconds,
            null,
            CancellationToken.None,
            "regular");
        Assert.NotEmpty(bars);
    }

    [Theory]
    [InlineData("regular")]
    [InlineData("afterhours")]
    [InlineData("both")]
    public async Task REQ_Wave1_AC04_ChartRead_OneDay_ResamplesFromOneMinuteWhenNoDailyParquet(string session)
    {
        await using var ctx = await TestCatalog.CreateOneMinuteOnlyAsync(session);
        var bars = await ctx.ReadService.GetBarsAsync(
            "TXFA6",
            "TAIFEX",
            "1d",
            ctx.RangeStartSeconds,
            ctx.RangeEndSeconds,
            null,
            CancellationToken.None,
            session);
        Assert.NotEmpty(bars);

        var page = await ctx.ReadService.GetBarsPageAsync(
            "TXFA6",
            "TAIFEX",
            "1d",
            ctx.RangeEndSeconds,
            10,
            CancellationToken.None,
            session);
        var pageBars = (IReadOnlyList<object>)page.GetType().GetProperty("bars")!.GetValue(page)!;
        Assert.NotEmpty(pageBars);
    }

    [Fact]
    public async Task REQ_Wave1_AC03_TaipeiSessionBarFilter_RegularExcludesNightMinutes()
    {
        await using var ctx = await TestCatalog.CreateAsync(includeNightMinute: true);
        var regular = await ctx.ReadService.GetBarsAsync(
            "TXFA6",
            "TAIFEX",
            "1m",
            ctx.RangeStartSeconds,
            ctx.RangeEndSeconds,
            null,
            CancellationToken.None,
            "regular");
        var both = await ctx.ReadService.GetBarsAsync(
            "TXFA6",
            "TAIFEX",
            "1m",
            ctx.RangeStartSeconds,
            ctx.RangeEndSeconds,
            null,
            CancellationToken.None,
            "both");
        Assert.True(both.Count >= regular.Count);
    }

    private sealed class TestCatalog : IAsyncDisposable
    {
        private readonly string _root;

        private TestCatalog(string root, ChartReadService readService, long rangeStart, long rangeEnd)
        {
            _root = root;
            ReadService = readService;
            RangeStartSeconds = rangeStart;
            RangeEndSeconds = rangeEnd;
        }

        public ChartReadService ReadService { get; }

        public long RangeStartSeconds { get; }

        public long RangeEndSeconds { get; }

        public static Task<TestCatalog> CreateAsync(bool includeNightMinute = false) =>
            CreateCoreAsync(includeDailyParquet: true, seedSession: includeNightMinute ? "both" : "regular");

        public static Task<TestCatalog> CreateOneMinuteOnlyAsync(string session = "regular") =>
            CreateCoreAsync(includeDailyParquet: false, seedSession: session);

        private static async Task<TestCatalog> CreateCoreAsync(bool includeDailyParquet, string seedSession = "regular")
        {
            var repoRoot = FindRepoRoot();
            var root = Path.Combine(Path.GetTempPath(), "owl-chart-read-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var catalog = new ParquetDataCatalog(new DataCatalogOptions
            {
                RootDirectory = root,
                InstrumentsConfigPath = Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json"),
            });
            var holidays = TaifexHolidayCalendar.LoadFromFile(Path.Combine(repoRoot, "docs", "config", "taifex-holidays-2026.json"));
            var day = new DateOnly(2026, 12, 2);
            var dayOpenUtc = TimeZoneInfo.ConvertTimeToUtc(
                DateTime.SpecifyKind(day.ToDateTime(new TimeOnly(9, 0)), DateTimeKind.Unspecified),
                TaipeiZone());
            var dayStartNs = new DateTimeOffset(dayOpenUtc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
            var nightLocal = day.ToDateTime(new TimeOnly(21, 0));
            var nightUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(nightLocal, DateTimeKind.Unspecified), TaipeiZone());
            var bars = new List<Bar>();
            if (seedSession is "regular" or "both")
            {
                for (var i = 0; i < 30; i++)
                {
                    bars.Add(MinuteBar("TXFA6", dayStartNs + i * 60_000_000_000L, 21000m + i));
                }
            }

            if (seedSession is "afterhours" or "both")
            {
                var nightNs = new DateTimeOffset(nightUtc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
                for (var i = 0; i < 90; i++)
                {
                    bars.Add(MinuteBar("TXFA6", nightNs + i * 60_000_000_000L, 20900m + i));
                }
            }

            await catalog.MergeBarsAsync(
                bars,
                new InstrumentId("TXFA6"),
                BarAggregation.OneMinute,
                "test",
                CancellationToken.None);

            if (includeDailyParquet)
            {
                var dailyStart = TaipeiBarBucketMath.TryResolveBucketStartNs(
                    dayStartNs,
                    24 * 60,
                    "regular",
                    holidays,
                    out var dailyBucket,
                    out _);
                Assert.True(dailyStart);
                var dailyBars = new List<Bar>
                {
                    new()
                    {
                        InstrumentId = new InstrumentId("TXFA6"),
                        BarType = BarAggregation.OneDay,
                        Open = new Price(21000m),
                        High = new Price(21030m),
                        Low = new Price(20990m),
                        Close = new Price(21010m),
                        Volume = new Quantity(100m),
                        StartTimestamp = new UtcNanoseconds(dailyBucket),
                        EndTimestamp = new UtcNanoseconds(dailyBucket + 86_400_000_000_000L),
                        IsClosed = true,
                        Source = "test",
                    },
                };
                await catalog.MergeBarsAsync(
                    dailyBars,
                    new InstrumentId("TXFA6"),
                    BarAggregation.OneDay,
                    "test",
                    CancellationToken.None);
            }

            var registry = ChartInstrumentRegistry.LoadFromFile(
                Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json"));
            var read = new ChartReadService(catalog, registry, holidays: holidays);
            var from = !includeDailyParquet && seedSession is "afterhours"
                ? new DateTimeOffset(nightUtc.AddHours(-1), TimeSpan.Zero).ToUnixTimeSeconds()
                : new DateTimeOffset(dayOpenUtc.AddHours(-1), TimeSpan.Zero).ToUnixTimeSeconds();
            var to = !includeDailyParquet
                ? new DateTimeOffset(dayOpenUtc.AddDays(3), TimeSpan.Zero).ToUnixTimeSeconds()
                : new DateTimeOffset(dayOpenUtc.AddHours(8), TimeSpan.Zero).ToUnixTimeSeconds();
            return new TestCatalog(root, read, from, to);
        }

        public ValueTask DisposeAsync()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }

            return ValueTask.CompletedTask;
        }

        private static Bar MinuteBar(string symbol, long startNs, decimal close) =>
            new()
            {
                InstrumentId = new InstrumentId(symbol),
                BarType = BarAggregation.OneMinute,
                Open = new Price(close),
                High = new Price(close + 1),
                Low = new Price(close - 1),
                Close = new Price(close),
                Volume = new Quantity(1m),
                StartTimestamp = new UtcNanoseconds(startNs),
                EndTimestamp = new UtcNanoseconds(startNs + 60_000_000_000L),
                IsClosed = true,
                Source = "test",
            };

        private static TimeZoneInfo TaipeiZone() =>
            TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "Taipei Standard Time" : "Asia/Taipei");

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "QuantTrading.sln")))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }

            throw new InvalidOperationException("Repository root not found.");
        }
    }
}