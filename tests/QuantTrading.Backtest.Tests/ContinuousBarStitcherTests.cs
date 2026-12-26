namespace QuantTrading.Backtest.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Backtest.BarMode;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy;
using QuantTrading.TradingCalendar;

public sealed class ContinuousBarStitcherTests
{
    [Fact]
    public void REQ_SymbolSettings_AC09_Segments_SplitAtRollover1330_Taipei_Dec2026()
    {
        var holidays = LoadHolidays();
        var instruments = GetInstrumentsPath();
        var taifex = TaifexContractRollover.Load(instruments, holidays);
        var resolver = new SymbolContinuousContractResolver(holidays, taifex, new Dictionary<string, string> { ["TX"] = "TXF" });
        var symbol = BuildTxContinuous();
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var rangeStart = TaipeiUtc(new DateOnly(2026, 12, 15), new TimeOnly(9, 0), tz);
        var rangeEnd = TaipeiUtc(new DateOnly(2026, 12, 17), new TimeOnly(9, 0), tz);

        var segments = resolver.GetSegmentsCoveringRange(symbol, rangeStart, rangeEnd, "both");
        Assert.True(segments.Count >= 2);
        var dec = segments.First(s => s.ExpiryYyyyMm == "202612");
        var jan = segments.First(s => s.ExpiryYyyyMm == "202701");
        Assert.Equal("TXFL6", dec.BrokerSymbol);
        Assert.Equal("TXFA7", jan.BrokerSymbol);
        Assert.Equal(dec.SegmentEndExclusive, jan.SegmentStartInclusive);
        var handoffLocal = TimeZoneInfo.ConvertTime(
            DateTimeOffset.FromUnixTimeMilliseconds(jan.SegmentStartInclusive.Value / 1_000_000L),
            tz);
        Assert.Equal(new DateOnly(2026, 12, 16), DateOnly.FromDateTime(handoffLocal.DateTime));
        Assert.Equal(new TimeOnly(15, 0), TimeOnly.FromDateTime(handoffLocal.DateTime));
        Assert.Equal(new DateOnly(2026, 12, 16), resolver.GetUpcomingRollovers(symbol, new DateOnly(2026, 12, 1), 4)
            .First(r => r.FromExpiryYyyyMm == "202612").RolloverTradingDay);
    }

    [Fact]
    public async Task REQ_SymbolSettings_AC10_Stitcher_TwoContracts_NoDuplicateAtRollover()
    {
        var holidays = LoadHolidays();
        var instruments = GetInstrumentsPath();
        var taifex = TaifexContractRollover.Load(instruments, holidays);
        var resolver = new SymbolContinuousContractResolver(holidays, taifex, new Dictionary<string, string> { ["TX"] = "TXF" });
        var symbol = BuildTxContinuous();
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var handoff = TaipeiUtc(new DateOnly(2026, 12, 16), new TimeOnly(15, 0), tz);
        var rangeStart = TaipeiUtc(new DateOnly(2026, 12, 16), new TimeOnly(13, 0), tz);
        var rangeEnd = TaipeiUtc(new DateOnly(2026, 12, 16), new TimeOnly(15, 5), tz);

        var catalog = new MemoryBarCatalog();
        catalog.Add(MakeBar("TXFL6", TaipeiUtc(new DateOnly(2026, 12, 16), new TimeOnly(13, 29), tz), 100m));
        catalog.Add(MakeBar("TXFA7", TaipeiUtc(new DateOnly(2026, 12, 16), new TimeOnly(15, 1), tz), 110m));

        var loader = new BarHistoricalLoader(catalog, holidays, _ => symbol, resolver);
        var bars = await loader.LoadAsync(
            new BarDataSeriesConfig("TX_CONT", "1m", "both"),
            rangeStart,
            rangeEnd,
            null,
            CancellationToken.None);

        Assert.Equal(2, bars.Count);
        Assert.NotEqual(bars[0].EndTimestamp.Value, bars[1].StartTimestamp.Value);
        Assert.True(bars[0].EndTimestamp.Value <= handoff.Value);
        Assert.True(bars[1].StartTimestamp.Value >= handoff.Value);
        Assert.Contains("202612", bars[0].Source, StringComparison.Ordinal);
        Assert.Contains("202701", bars[1].Source, StringComparison.Ordinal);
        Assert.Equal(2, bars.Select(b => b.StartTimestamp.Value).Distinct().Count());
        Assert.All(bars, b => Assert.Equal("TX_CONT", b.InstrumentId.Value));
    }

    [Fact]
    public async Task REQ_Parity_AC07_Stitcher_MergesCanonicalAndBrokerCodes_SameContract()
    {
        var holidays = LoadHolidays();
        var taifex = TaifexContractRollover.Load(GetInstrumentsPath(), holidays);
        var resolver = new SymbolContinuousContractResolver(holidays, taifex, new Dictionary<string, string> { ["TX"] = "TXF" });
        var symbol = BuildTxContinuousDaysBeforeExpiry();
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var marDay = new DateOnly(2027, 3, 10);
        var catalog = new MemoryBarCatalog();
        for (var minute = 0; minute < 50; minute++)
        {
            catalog.Add(MakeBar("TX-202703", TaipeiUtc(marDay, new TimeOnly(9, minute), tz), 17_000m + minute));
        }

        for (var minute = 51; minute < 56; minute++)
        {
            catalog.Add(MakeBar("TXFC7", TaipeiUtc(marDay, new TimeOnly(9, minute), tz), 99_990m + minute));
        }

        var loader = new BarHistoricalLoader(catalog, holidays, _ => symbol, resolver);
        var start = TaipeiUtc(marDay, new TimeOnly(8, 59), tz);
        var end = TaipeiUtc(marDay.AddDays(1), new TimeOnly(0, 0), tz);
        var bars = await loader.LoadAsync(
            new BarDataSeriesConfig("TX_CONT", "1m", "all"),
            start,
            end,
            null,
            CancellationToken.None);

        Assert.Equal(55, bars.Count);
        Assert.Equal(50, bars.Count(b => b.Close.Value < 99_000m));
        Assert.Equal(5, bars.Count(b => b.Close.Value >= 99_990m));
    }

    [Fact]
    public async Task REQ_Parity_AC08_Stitcher_MergesAcrossSegmentsAndBrokerAliases()
    {
        var holidays = LoadHolidays();
        var taifex = TaifexContractRollover.Load(GetInstrumentsPath(), holidays);
        var resolver = new SymbolContinuousContractResolver(holidays, taifex, new Dictionary<string, string> { ["TX"] = "TXF" });
        var symbol = BuildTxContinuousDaysBeforeExpiry();
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var decDay = new DateOnly(2026, 12, 10);
        var marDay = new DateOnly(2027, 3, 10);
        var catalog = new MemoryBarCatalog();
        for (var minute = 1; minute <= 30; minute++)
        {
            catalog.Add(MakeBar("TXFL6", TaipeiUtc(decDay, new TimeOnly(9, minute), tz), 16_000m + minute));
        }

        for (var minute = 0; minute < 20; minute++)
        {
            catalog.Add(MakeBar("TX-202703", TaipeiUtc(marDay, new TimeOnly(9, minute), tz), 17_000m + minute));
        }

        for (var minute = 0; minute < 5; minute++)
        {
            catalog.Add(MakeBar("TXFC7", TaipeiUtc(marDay, new TimeOnly(10, minute), tz), 99_990m + minute));
        }

        var loader = new BarHistoricalLoader(catalog, holidays, _ => symbol, resolver);
        var start = TaipeiUtc(decDay, new TimeOnly(8, 59), tz);
        var end = TaipeiUtc(marDay.AddDays(1), new TimeOnly(0, 0), tz);
        var bars = await loader.LoadAsync(
            new BarDataSeriesConfig("TX_CONT", "1m", "all"),
            start,
            end,
            null,
            CancellationToken.None);

        Assert.Equal(55, bars.Count);
        Assert.Equal(30, bars.Count(b => b.Close.Value is >= 16_000m and < 17_000m));
        Assert.Equal(20, bars.Count(b => b.Close.Value is >= 17_000m and < 99_000m));
        Assert.Equal(5, bars.Count(b => b.Close.Value >= 99_990m));
    }

    [Fact]
    public async Task REQ_RolloverHandoff_AC06_ExpiryDay_Regular_DoesNotSplice1330To1345_FromNextContract()
    {
        var holidays = LoadHolidays();
        var instruments = GetInstrumentsPath();
        var taifex = TaifexContractRollover.Load(instruments, holidays);
        var resolver = new SymbolContinuousContractResolver(holidays, taifex, new Dictionary<string, string> { ["TX"] = "TXF" });
        var symbol = BuildTxContinuous() with
        {
            ContinuousConfig = BuildTxContinuous().ContinuousConfig! with
            {
                BackAdjustmentMode = ContinuousBackAdjustmentMode.None,
            },
        };
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var day = new DateOnly(2026, 12, 16);
        var rangeStart = TaipeiUtc(day, new TimeOnly(13, 0), tz);
        var rangeEnd = TaipeiUtc(day, new TimeOnly(13, 46), tz);
        var catalog = new MemoryBarCatalog();
        foreach (var minute in Enumerable.Range(0, 31))
        {
            catalog.Add(MakeBar("TXFL6", TaipeiUtc(day, new TimeOnly(13, minute), tz), 100m + minute));
        }

        foreach (var minute in Enumerable.Range(30, 16))
        {
            catalog.Add(MakeBar("TXFA7", TaipeiUtc(day, new TimeOnly(13, minute), tz), 200m + minute));
        }

        var loader = new BarHistoricalLoader(catalog, holidays, _ => symbol, resolver);
        var bars = await loader.LoadAsync(
            new BarDataSeriesConfig("TX_CONT", "1m", "regular"),
            rangeStart,
            rangeEnd,
            null,
            CancellationToken.None);

        Assert.DoesNotContain(bars, b => b.Source.Contains("202701", StringComparison.Ordinal));
        Assert.All(bars, b => Assert.Contains("202612", b.Source, StringComparison.Ordinal));
        if (bars.Count > 0)
        {
            var last = bars[^1];
            var lastLocal = TimeZoneInfo.ConvertTime(
                DateTimeOffset.FromUnixTimeMilliseconds(last.EndTimestamp.Value / 1_000_000L),
                tz);
            Assert.True(TimeOnly.FromDateTime(lastLocal.DateTime) <= new TimeOnly(13, 30));
        }
    }

    [Theory]
    [InlineData("1m")]
    [InlineData("5m")]
    [InlineData("15m")]
    [InlineData("30m")]
    [InlineData("60m")]
    public async Task REQ_RolloverHandoff_AC07_BothSession_MultiTimeframe_ZeroDuplicateTimestampsAtHandoff(string interval)
    {
        var holidays = LoadHolidays();
        var instruments = GetInstrumentsPath();
        var taifex = TaifexContractRollover.Load(instruments, holidays);
        var resolver = new SymbolContinuousContractResolver(holidays, taifex, new Dictionary<string, string> { ["TX"] = "TXF" });
        var symbol = BuildTxContinuous() with
        {
            ContinuousConfig = BuildTxContinuous().ContinuousConfig! with
            {
                BackAdjustmentMode = ContinuousBackAdjustmentMode.Difference,
            },
        };
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var day = new DateOnly(2026, 12, 16);
        var catalog = new MemoryBarCatalog();
        foreach (var minute in Enumerable.Range(0, 46))
        {
            var time = new TimeOnly(12, 0).Add(TimeSpan.FromMinutes(minute));
            if (time >= new TimeOnly(13, 45))
            {
                break;
            }

            catalog.Add(MakeBar("TXFL6", TaipeiUtc(day, time, tz), 100m));
        }

        foreach (var minute in Enumerable.Range(0, 61))
        {
            var time = new TimeOnly(15, 0).Add(TimeSpan.FromMinutes(minute));
            catalog.Add(MakeBar("TXFA7", TaipeiUtc(day, time, tz), 110m));
        }

        var rangeStart = TaipeiUtc(day, new TimeOnly(12, 0), tz);
        var rangeEnd = TaipeiUtc(day, new TimeOnly(16, 1), tz);
        var loader = new BarHistoricalLoader(catalog, holidays, _ => symbol, resolver);
        var bars = await loader.LoadAsync(
            new BarDataSeriesConfig("TX_CONT", interval, "both"),
            rangeStart,
            rangeEnd,
            null,
            CancellationToken.None);

        var starts = bars.Select(b => b.StartTimestamp.Value).ToList();
        Assert.Equal(starts.Count, starts.Distinct().Count());
    }

    [Fact]
    public void REQ_SymbolSettings_AC11_BackAdjustment_DifferenceAndRatio()
    {
        var segments = new[]
        {
            new ContinuousContractSegment
            {
                ExpiryYyyyMm = "202612",
                CanonicalSymbol = "TX202612",
                BrokerSymbol = "TXFL6",
                SegmentStartInclusive = new UtcNanoseconds(0),
                SegmentEndExclusive = new UtcNanoseconds(200),
                RolloverTradingDay = new DateOnly(2026, 1, 1),
            },
            new ContinuousContractSegment
            {
                ExpiryYyyyMm = "202701",
                CanonicalSymbol = "TX202701",
                BrokerSymbol = "TXFA7",
                SegmentStartInclusive = new UtcNanoseconds(200),
                SegmentEndExclusive = new UtcNanoseconds(400),
                RolloverTradingDay = new DateOnly(2026, 2, 1),
            },
        };

        var bars = new List<Bar>
        {
            MakeBarAt("A", 50, 100m, 100m),
            MakeBarAt("A", 150, 103m, 103m),
            MakeBarAt("B", 200, 110m, 110m),
            MakeBarAt("B", 300, 112m, 113m),
        };

        var none = ContinuousBarStitcher.ApplyBackAdjustment(bars, segments, ContinuousBackAdjustmentMode.None);
        Assert.Equal(110m, none[2].Open.Value);
        Assert.Equal(112m, none[3].Open.Value);

        var diff = ContinuousBarStitcher.ApplyBackAdjustment(bars, segments, ContinuousBackAdjustmentMode.Difference);
        Assert.Equal(112m, diff[3].Open.Value);
        Assert.Equal(112m, diff[2].Close.Value);
        Assert.Equal(112m, diff[3].Open.Value);

        var ratio = ContinuousBarStitcher.ApplyBackAdjustment(bars, segments, ContinuousBackAdjustmentMode.Ratio);
        Assert.Equal(bars[3].Open.Value, ratio[3].Open.Value);
        Assert.Equal(bars[3].Close.Value, ratio[3].Close.Value);
        Assert.True(ratio[0].Open.Value > bars[0].Open.Value);
        Assert.True(ratio[1].Close.Value > bars[1].Close.Value);
    }

    [Fact]
    public async Task REQ_SymbolSettings_AC12_Stitcher_FallbackToRoot_WhenNoMonthlyData()
    {
        var holidays = LoadHolidays();
        var resolver = new SymbolContinuousContractResolver(holidays);
        var symbol = BuildTxContinuousDaysBeforeExpiry() with { Symbol = "TX" };
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var catalog = new MemoryBarCatalog();
        catalog.Add(MakeBar("TX", TaipeiUtc(new DateOnly(2026, 12, 16), new TimeOnly(10, 0), tz), 50m));

        var loader = new BarHistoricalLoader(catalog, holidays, _ => symbol, resolver);
        var bars = await loader.LoadAsync(
            new BarDataSeriesConfig("TX", "1m", "all"),
            TaipeiUtc(new DateOnly(2026, 12, 16), new TimeOnly(9, 0), tz),
            TaipeiUtc(new DateOnly(2026, 12, 16), new TimeOnly(11, 0), tz),
            null,
            CancellationToken.None);

        Assert.Single(bars);
        Assert.Equal(50m, bars[0].Open.Value);
    }

    [Fact]
    public async Task REQ_Parity_AC09_Stitcher_DoesNotFallbackRoot_WhenContinuousSymbolDiffersFromRoot()
    {
        var holidays = LoadHolidays();
        var resolver = new SymbolContinuousContractResolver(holidays);
        var symbol = BuildTxContinuousDaysBeforeExpiry();
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var catalog = new MemoryBarCatalog();
        catalog.Add(MakeBar("TX", TaipeiUtc(new DateOnly(2026, 12, 16), new TimeOnly(10, 0), tz), 50m));

        var loader = new BarHistoricalLoader(catalog, holidays, _ => symbol, resolver);
        var bars = await loader.LoadAsync(
            new BarDataSeriesConfig("TX_CONT", "1m", "all"),
            TaipeiUtc(new DateOnly(2026, 12, 16), new TimeOnly(9, 0), tz),
            TaipeiUtc(new DateOnly(2026, 12, 16), new TimeOnly(11, 0), tz),
            null,
            CancellationToken.None);

        Assert.Empty(bars);
    }

    [Fact]
    public async Task REQ_SymbolSettings_AC13_Backtest_OnStitchedTxCont()
    {
        var holidays = LoadHolidays();
        var instruments = GetInstrumentsPath();
        var taifex = TaifexContractRollover.Load(instruments, holidays);
        var resolver = new SymbolContinuousContractResolver(holidays, taifex, new Dictionary<string, string> { ["TX"] = "TXF" });
        var symbol = BuildTxContinuous();
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var start = TaipeiUtc(new DateOnly(2026, 12, 16), new TimeOnly(9, 0), tz);
        var end = TaipeiUtc(new DateOnly(2026, 12, 16), new TimeOnly(10, 0), tz);
        var activeSeg = resolver.GetSegmentsCoveringRange(symbol, start, end).First();

        var catalog = new MemoryBarCatalog();
        for (var i = 0; i < 30; i++)
        {
            var minute = Math.Min(i, 59);
            var t = TaipeiUtc(new DateOnly(2026, 12, 16), new TimeOnly(9, minute), tz);
            var id = activeSeg.BrokerSymbol ?? activeSeg.CanonicalSymbol;
            catalog.Add(MakeBar(id, t, 100m + i));
        }

        var loader = new BarHistoricalLoader(catalog, holidays, _ => symbol, resolver);
        var loaded = await loader.LoadAsync(
            new BarDataSeriesConfig("TX_CONT", "1m", "all"),
            start,
            end,
            null,
            CancellationToken.None);
        Assert.NotEmpty(loaded);

        var engine = new BarModeStrategyBacktestEngine(loader);
        var result = engine.RunWithLoadedSeries(
            new BarModeBacktestRequest
            {
                Strategy = new HoldProbe { MaxBarsBack = 2 },
                Data1 = new BarDataSeriesConfig("TX_CONT", "1m", "regular"),
                ReferenceSeries = [],
                StartInclusive = start,
                EndExclusive = end,
                PointValueTwd = 200m,
            },
            [loaded]);

        Assert.NotEmpty(result.Fills);
    }

    [Theory]
    [InlineData("regular", 0)]
    [InlineData("both", 0)]
    [InlineData("afterhours", 0)]
    [InlineData("regular", -1)]
    [InlineData("both", -1)]
    [InlineData("afterhours", -1)]
    public async Task REQ_RolloverHandoff_AC08_Daily_TradingDateStitch_AndDifferenceShift(
        string session,
        int nthOffset)
    {
        var holidays = LoadHolidays();
        var instruments = GetInstrumentsPath();
        var taifex = TaifexContractRollover.Load(instruments, holidays);
        var resolver = new SymbolContinuousContractResolver(holidays, taifex, new Dictionary<string, string> { ["TX"] = "TXF" });
        var symbol = BuildTxContinuous(nthOffset) with
        {
            ContinuousConfig = BuildTxContinuous(nthOffset).ContinuousConfig! with
            {
                BackAdjustmentMode = ContinuousBackAdjustmentMode.Difference,
            },
        };
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var rolloverDay = nthOffset == 0 ? new DateOnly(2026, 12, 16) : new DateOnly(2026, 12, 15);
        var firstNewDay = nthOffset == 0 ? new DateOnly(2026, 12, 17) : new DateOnly(2026, 12, 16);
        const decimal shift = 266m;
        var catalog = new MemoryBarCatalog();
        for (var day = rolloverDay.AddDays(-1); day <= firstNewDay.AddDays(1); day = day.AddDays(1))
        {
            if (day <= rolloverDay)
            {
                catalog.Add(MakeDailyBar("TXFL6", day, 100m));
            }
            else
            {
                catalog.Add(MakeDailyBar("TXFA7", day, 366m));
            }
        }

        var rangeStart = TaipeiUtc(rolloverDay.AddDays(-5), new TimeOnly(0, 0), tz);
        var rangeEnd = TaipeiUtc(firstNewDay.AddDays(2), new TimeOnly(0, 0), tz);
        var loader = new BarHistoricalLoader(catalog, holidays, _ => symbol, resolver);
        var bars = await loader.LoadAsync(
            new BarDataSeriesConfig("TX_CONT", "1d", session),
            rangeStart,
            rangeEnd,
            null,
            CancellationToken.None);

        var byDay = bars.ToDictionary(b => TradingDay(b, tz));
        Assert.Contains(rolloverDay, byDay.Keys);
        Assert.Contains(firstNewDay, byDay.Keys);
        Assert.Contains("202612", byDay[rolloverDay].Source, StringComparison.Ordinal);
        Assert.Contains("202701", byDay[firstNewDay].Source, StringComparison.Ordinal);
        Assert.Equal(100m + shift, byDay[rolloverDay].Close.Value);
        Assert.Equal(100m + shift, byDay[rolloverDay.AddDays(-1)].Close.Value);
        Assert.Equal(366m, byDay[firstNewDay].Close.Value);
        Assert.Equal(byDay.Count, byDay.Keys.Distinct().Count());
    }

    private static DateOnly TradingDay(Bar bar, TimeZoneInfo tz)
    {
        var local = TimeZoneInfo.ConvertTime(
            DateTimeOffset.FromUnixTimeMilliseconds(bar.StartTimestamp.Value / 1_000_000L),
            tz);
        return DateOnly.FromDateTime(local.DateTime);
    }

    private static Bar MakeDailyBar(string instrumentId, DateOnly tradingDay, decimal close)
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var ts = TaipeiUtc(tradingDay, new TimeOnly(0, 0), tz);
        return MakeBarRange(instrumentId, ts, ts, close, close) with { BarType = BarAggregation.OneDay };
    }

    private static SymbolDefinition BuildTxContinuousDaysBeforeExpiry() =>
        new()
        {
            Symbol = "TX_CONT",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 200,
            Currency = "TWD",
            Sessions = SymbolSessionTemplates.Resolve(SymbolSessionTemplates.TaifexDayNight),
            IsContinuous = true,
            IsBuiltIn = false,
            ContinuousConfig = new ContinuousFuturesConfig
            {
                RootSymbol = "TX",
                ContractMonths = Enumerable.Range(1, 12).ToList(),
                ContractCodePrefix = "TXF",
                RolloverRuleType = CustomRolloverRuleKind.DaysBeforeExpiry,
                DaysBeforeExpiry = new DaysBeforeExpiryRolloverRule { TradingDaysBeforeExpiry = 2 },
                RolloverTime = new TimeOnly(13, 30),
                BackAdjustmentMode = ContinuousBackAdjustmentMode.None,
            },
        };

    private static SymbolDefinition BuildTxContinuous(int nthOffset = 0) =>
        new()
        {
            Symbol = "TX_CONT",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 200,
            Currency = "TWD",
            Sessions = SymbolSessionTemplates.Resolve(SymbolSessionTemplates.TaifexDayNight),
            IsContinuous = true,
            IsBuiltIn = false,
            ContinuousConfig = new ContinuousFuturesConfig
            {
                RootSymbol = "TX",
                ContractMonths = Enumerable.Range(1, 12).ToList(),
                ContractCodePrefix = "TXF",
                RolloverRuleType = CustomRolloverRuleKind.NthWeekdayOfMonth,
                NthWeekday = new NthWeekdayRolloverRule { Nth = 3, Weekday = DayOfWeek.Wednesday, TradingDayOffset = nthOffset },
                RolloverTime = new TimeOnly(13, 30),
                BackAdjustmentMode = ContinuousBackAdjustmentMode.None,
            },
        };

    private sealed class HoldProbe : Strategy.StrategyBase
    {
        protected override void OnBarUpdate()
        {
            if (Data1.CurrentBar == MaxBarsBack)
            {
                Buy(1);
            }
        }
    }

    private static UtcNanoseconds TaipeiUtc(DateOnly day, TimeOnly time, TimeZoneInfo tz)
    {
        var local = day.ToDateTime(time);
        var offset = tz.GetUtcOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified));
        return new UtcNanoseconds(new DateTimeOffset(local, offset).ToUniversalTime().ToUnixTimeMilliseconds() * 1_000_000L);
    }

    private static Bar MakeBar(string instrumentId, UtcNanoseconds end, decimal close)
    {
        var start = new UtcNanoseconds(end.Value - 60_000_000_000L);
        return MakeBarRange(instrumentId, start, end, close, close);
    }

    private static Bar MakeBarAt(string tag, long endNs, decimal close, decimal nextOpen)
    {
        var start = endNs - 50;
        return MakeBarRange(tag, new UtcNanoseconds(start), new UtcNanoseconds(endNs), close, close);
    }

    private static Bar MakeBarRange(string instrumentId, UtcNanoseconds start, UtcNanoseconds end, decimal open, decimal close)
    {
        return new Bar
        {
            InstrumentId = new InstrumentId(instrumentId),
            BarType = BarAggregation.OneMinute,
            StartTimestamp = start,
            EndTimestamp = end,
            Open = new Price(open),
            High = new Price(Math.Max(open, close)),
            Low = new Price(Math.Min(open, close)),
            Close = new Price(close),
            Volume = new Quantity(1m),
            IsClosed = true,
            Source = "test",
        };
    }

    private static TaifexHolidayCalendar LoadHolidays()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        return TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
    }

    private static string GetInstrumentsPath() =>
        Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "config", "instruments.taifex.json"));

    private sealed class MemoryBarCatalog : IDataCatalog
    {
        private readonly List<Bar> _bars = [];

        public void Add(Bar bar) => _bars.Add(bar);

        public Task<IReadOnlyList<Instrument>> GetInstrumentsAsync(InstrumentQuery query, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Instrument>>([]);

        public Task ImportBarsAsync(BarImportRequest request, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<CatalogImportResult> ImportFromProfileAsync(CatalogImportRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<Bar> ReadBarsAsync(BarQuery query, CancellationToken cancellationToken)
        {
            var rows = _bars.Where(b =>
                string.Equals(b.InstrumentId.Value, query.InstrumentId.Value, StringComparison.OrdinalIgnoreCase)
                && string.Equals(b.BarType.Value, query.BarType.Value, StringComparison.OrdinalIgnoreCase)
                && b.StartTimestamp.Value < query.EndExclusive.Value
                && b.EndTimestamp.Value > query.StartInclusive.Value);
            return rows.ToAsyncEnumerable();
        }

        public IAsyncEnumerable<TradeTick> ReadTradesAsync(TradeQuery query, CancellationToken cancellationToken) =>
            AsyncEnumerable.Empty<TradeTick>();
    }
}