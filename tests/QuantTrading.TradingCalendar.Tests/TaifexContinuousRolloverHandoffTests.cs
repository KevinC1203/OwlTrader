namespace QuantTrading.TradingCalendar.Tests;

using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class TaifexContinuousRolloverHandoffTests
{
    [Fact]
    public void REQ_RolloverHandoff_AC01_ExpiryDay_Both_NewContractStartsAt1500_Dec2026()
    {
        var holidays = LoadHolidays();
        var symbol = BuildTxContinuous(nthOffset: 0);
        var handoff = TaifexContinuousRolloverHandoff.ComputeStitchHandoffUtc(
            new DateOnly(2026, 12, 16),
            symbol,
            "both",
            holidays);
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var local = TimeZoneInfo.ConvertTime(
            DateTimeOffset.FromUnixTimeMilliseconds(handoff.Value / 1_000_000L),
            tz);
        Assert.Equal(new DateOnly(2026, 12, 16), DateOnly.FromDateTime(local.DateTime));
        Assert.Equal(new TimeOnly(15, 0), TimeOnly.FromDateTime(local.DateTime));
    }

    [Fact]
    public void REQ_RolloverHandoff_AC02_ExpiryDay_Regular_NewContractStartsNextDay0845_Dec2026()
    {
        var holidays = LoadHolidays();
        var symbol = BuildTxContinuous(nthOffset: 0);
        var handoff = TaifexContinuousRolloverHandoff.ComputeStitchHandoffUtc(
            new DateOnly(2026, 12, 16),
            symbol,
            "regular",
            holidays);
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var local = TimeZoneInfo.ConvertTime(
            DateTimeOffset.FromUnixTimeMilliseconds(handoff.Value / 1_000_000L),
            tz);
        Assert.Equal(new DateOnly(2026, 12, 17), DateOnly.FromDateTime(local.DateTime));
        Assert.Equal(new TimeOnly(8, 45), TimeOnly.FromDateTime(local.DateTime));
    }

    [Fact]
    public void REQ_RolloverHandoff_AC03_OffsetMinusOne_Both_HandoffAt1500_OnRolloverDay()
    {
        var holidays = LoadHolidays();
        var symbol = BuildTxContinuous(nthOffset: -1);
        var handoff = TaifexContinuousRolloverHandoff.ComputeStitchHandoffUtc(
            new DateOnly(2026, 12, 15),
            symbol,
            "both",
            holidays);
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var local = TimeZoneInfo.ConvertTime(
            DateTimeOffset.FromUnixTimeMilliseconds(handoff.Value / 1_000_000L),
            tz);
        Assert.Equal(new DateOnly(2026, 12, 15), DateOnly.FromDateTime(local.DateTime));
        Assert.Equal(new TimeOnly(15, 0), TimeOnly.FromDateTime(local.DateTime));
    }

    [Fact]
    public void REQ_RolloverHandoff_AC04_OffsetMinusOne_Regular_HandoffNextTradingDay0845()
    {
        var holidays = LoadHolidays();
        var symbol = BuildTxContinuous(nthOffset: -1);
        var handoff = TaifexContinuousRolloverHandoff.ComputeStitchHandoffUtc(
            new DateOnly(2026, 12, 15),
            symbol,
            "regular",
            holidays);
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var local = TimeZoneInfo.ConvertTime(
            DateTimeOffset.FromUnixTimeMilliseconds(handoff.Value / 1_000_000L),
            tz);
        Assert.Equal(new DateOnly(2026, 12, 16), DateOnly.FromDateTime(local.DateTime));
        Assert.Equal(new TimeOnly(8, 45), TimeOnly.FromDateTime(local.DateTime));
    }

    [Fact]
    public void REQ_RolloverHandoff_AC05_LiveResolve_StillSwitchesAt1330_OnExpiryDay()
    {
        var holidays = LoadHolidays();
        var instruments = GetInstrumentsPath();
        var taifex = TaifexContractRollover.Load(instruments, holidays);
        var resolver = new SymbolContinuousContractResolver(holidays, taifex, new Dictionary<string, string> { ["TX"] = "TXF" });
        var symbol = BuildTxContinuous(nthOffset: 0);
        var rollDay = new DateOnly(2026, 12, 16);
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var before = new DateTimeOffset(rollDay.ToDateTime(new TimeOnly(13, 29)), tz.GetUtcOffset(rollDay.ToDateTime(TimeOnly.MinValue)));
        var at1330 = new DateTimeOffset(rollDay.ToDateTime(new TimeOnly(13, 30)), tz.GetUtcOffset(rollDay.ToDateTime(TimeOnly.MinValue)));
        var gapBeforeNight = new DateTimeOffset(rollDay.ToDateTime(new TimeOnly(14, 0)), tz.GetUtcOffset(rollDay.ToDateTime(TimeOnly.MinValue)));

        Assert.Equal("202612", resolver.ResolveActiveContract(symbol, before.ToUniversalTime()).ExpiryYyyyMm);
        Assert.Equal("202701", resolver.ResolveActiveContract(symbol, at1330.ToUniversalTime()).ExpiryYyyyMm);
        Assert.Equal("202701", resolver.ResolveActiveContract(symbol, gapBeforeNight.ToUniversalTime()).ExpiryYyyyMm);
    }

    private static SymbolDefinition BuildTxContinuous(int nthOffset) =>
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