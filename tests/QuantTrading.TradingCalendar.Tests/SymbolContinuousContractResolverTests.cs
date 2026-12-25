namespace QuantTrading.TradingCalendar.Tests;

using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class SymbolContinuousContractResolverTests
{
    [Fact]
    public void REQ_SymbolSettings_AC03_ThirdWednesday_AnchorsLastTradingDay_Jan2027()
    {
        var holidays = LoadHolidays();
        var instruments = GetInstrumentsPath();
        var taifex = TaifexContractRollover.Load(instruments, holidays);
        var resolver = new SymbolContinuousContractResolver(holidays, taifex, new Dictionary<string, string> { ["TX"] = "TXF" });
        var symbol = BuildTxContinuous(CustomRolloverRuleKind.NthWeekdayOfMonth, nthOffset: 0);

        var row = resolver.GetUpcomingRollovers(symbol, new DateOnly(2026, 12, 1), 3)
            .First(r => r.FromExpiryYyyyMm == "202612");
        Assert.Equal(new DateOnly(2026, 12, 16), taifex.GetLastTradingDay("TX", "202612"));
        Assert.Equal("202701", row.ToExpiryYyyyMm);
        Assert.Equal("TXFA7", row.ToBrokerMarketDataSymbol);
    }

    [Fact]
    public void REQ_SymbolSettings_AC04b_Sept2027_MidAutumnHoliday_ShiftsAnchorAndOffsets()
    {
        var holidays = LoadHolidays();
        var resolver = new SymbolContinuousContractResolver(holidays);
        var symbol = BuildTxContinuous(CustomRolloverRuleKind.NthWeekdayOfMonth, nthOffset: 0);
        var septRollover = resolver.GetUpcomingRollovers(symbol, new DateOnly(2027, 9, 1), 8)
            .First(r => r.FromExpiryYyyyMm == "202709");

        Assert.Equal(new DateOnly(2027, 9, 16), septRollover.RolloverTradingDay);

        var pre1Day = BuildTxContinuous(CustomRolloverRuleKind.NthWeekdayOfMonth, nthOffset: -1);
        var pre1 = resolver.GetUpcomingRollovers(pre1Day, new DateOnly(2027, 9, 1), 8)
            .First(r => r.FromExpiryYyyyMm == "202709");
        Assert.Equal(new DateOnly(2027, 9, 14), pre1.RolloverTradingDay);
    }

    [Fact]
    public void REQ_SymbolSettings_AC04_TradingDayBeforeThirdWednesday_SkipsHolidays()
    {
        var holidays = LoadHolidays();
        var instruments = GetInstrumentsPath();
        var taifex = TaifexContractRollover.Load(instruments, holidays);
        var resolver = new SymbolContinuousContractResolver(holidays, taifex, new Dictionary<string, string> { ["TX"] = "TXF" });
        var symbol = BuildTxContinuous(CustomRolloverRuleKind.NthWeekdayOfMonth, nthOffset: -1);

        var janRoll = resolver.GetUpcomingRollovers(symbol, new DateOnly(2027, 1, 1), 6)
            .First(r => r.FromExpiryYyyyMm == "202701");
        Assert.Equal(new DateOnly(2027, 1, 19), janRoll.RolloverTradingDay);
    }

    [Fact]
    public void REQ_SymbolSettings_AC05_RolloverTime_BeforeAndAfterSwitch()
    {
        var holidays = LoadHolidays();
        var instruments = GetInstrumentsPath();
        var taifex = TaifexContractRollover.Load(instruments, holidays);
        var resolver = new SymbolContinuousContractResolver(holidays, taifex, new Dictionary<string, string> { ["TX"] = "TXF" });
        var symbol = BuildTxContinuous(CustomRolloverRuleKind.DaysBeforeExpiry, tradingDaysBefore: 2)
            with
        {
            ContinuousConfig = BuildTxContinuous(CustomRolloverRuleKind.DaysBeforeExpiry, tradingDaysBefore: 2).ContinuousConfig! with
            {
                RolloverTime = new TimeOnly(13, 30),
            },
        };

        var rollDay = taifex.GetRollTriggerDay("TX", "202612");
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var before = new DateTimeOffset(rollDay.ToDateTime(new TimeOnly(13, 29)), tz.GetUtcOffset(rollDay.ToDateTime(TimeOnly.MinValue)));
        var after = new DateTimeOffset(rollDay.ToDateTime(new TimeOnly(13, 30)), tz.GetUtcOffset(rollDay.ToDateTime(TimeOnly.MinValue)));

        var stillDec = resolver.ResolveActiveContract(symbol, before.ToUniversalTime());
        var rolled = resolver.ResolveActiveContract(symbol, after.ToUniversalTime());
        Assert.Equal("202612", stillDec.ExpiryYyyyMm);
        Assert.Equal("202701", rolled.ExpiryYyyyMm);
    }

    [Fact]
    public void REQ_SymbolSettings_AC06_DaysBeforeExpiry_QuarterlyEsMonths()
    {
        var holidays = LoadHolidays();
        var resolver = new SymbolContinuousContractResolver(holidays);
        var symbol = new SymbolDefinition
        {
            Symbol = "ES_CONT",
            Exchange = "GLOBEX",
            PriceScaleDenominator = 100,
            MinMovement = 25,
            BigPointValue = 50,
            Currency = "USD",
            SessionTimeZone = "America/Chicago",
            Sessions = SymbolSessionTemplates.Resolve(SymbolSessionTemplates.CmeEs),
            IsContinuous = true,
            IsBuiltIn = false,
            ContinuousConfig = new ContinuousFuturesConfig
            {
                RootSymbol = "ES",
                ContractMonths = [3, 6, 9, 12],
                ContractCodePrefix = "ES",
                RolloverRuleType = CustomRolloverRuleKind.DaysBeforeExpiry,
                DaysBeforeExpiry = new DaysBeforeExpiryRolloverRule { TradingDaysBeforeExpiry = 5 },
                RolloverTime = new TimeOnly(16, 0),
                BackAdjustmentMode = ContinuousBackAdjustmentMode.None,
            },
        };

        var schedule = resolver.GetUpcomingRollovers(symbol, new DateOnly(2026, 1, 1), 4);
        Assert.NotEmpty(schedule);
        Assert.All(schedule.Select(s => int.Parse(s.ToExpiryYyyyMm[4..], System.Globalization.CultureInfo.InvariantCulture)),
            m => Assert.Contains(m, new[] { 3, 6, 9, 12 }));
    }

    private static SymbolDefinition BuildTxContinuous(CustomRolloverRuleKind kind, int nthOffset = 0, int tradingDaysBefore = 2) =>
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
                RolloverRuleType = kind,
                NthWeekday = kind == CustomRolloverRuleKind.NthWeekdayOfMonth
                    ? new NthWeekdayRolloverRule { Nth = 3, Weekday = DayOfWeek.Wednesday, TradingDayOffset = nthOffset }
                    : null,
                DaysBeforeExpiry = kind == CustomRolloverRuleKind.DaysBeforeExpiry
                    ? new DaysBeforeExpiryRolloverRule { TradingDaysBeforeExpiry = tradingDaysBefore }
                    : null,
                RolloverTime = new TimeOnly(13, 30),
                BackAdjustmentMode = ContinuousBackAdjustmentMode.None,
            },
        };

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
}