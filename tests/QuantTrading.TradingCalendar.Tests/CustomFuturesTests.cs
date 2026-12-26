namespace QuantTrading.TradingCalendar.Tests;

using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public class CustomFuturesTests
{
    [Theory]
    [InlineData("TX")]
    [InlineData("TXF")]
    public void REQ_CustomFutures_AC01_valid_symbol_root(string root)
    {
        Assert.True(CustomFuturesSymbolRootValidation.IsValid(root));
    }

    [Theory]
    [InlineData("TX_CONT")]
    [InlineData("A;B")]
    [InlineData("X=Y")]
    [InlineData("AB_CD")]
    public void REQ_CustomFutures_AC02_rejects_invalid_symbol_root_characters(string root)
    {
        Assert.False(CustomFuturesSymbolRootValidation.IsValid(root));
    }

    [Fact]
    public void REQ_CustomFutures_AC03_time_rollover_trading_days_and_month_offset()
    {
        var holidays = TaifexHolidayConfig.LoadForRepository(FindRepoRoot());
        var last = new DateOnly(2027, 1, 27);
        var cfg = new ContinuousFuturesConfig
        {
            RootSymbol = "TX",
            ContractMonths = [3, 6, 9, 12],
            RolloverRuleType = CustomRolloverRuleKind.DaysBeforeExpiry,
            RolloverTime = new TimeOnly(13, 30),
            RolloverMode = CustomFuturesRolloverMode.Time,
            TradingDaysPriorToExpiration = 2,
            OffsetMonthsPrior = 0,
        };
        var roll = CustomFuturesRolloverEngine.ResolveTimeRolloverTradingDay(last, cfg, holidays);
        Assert.Equal(holidays.AddTradingDays(last, -2), roll);
    }

    [Theory]
    [InlineData(CustomFuturesEventMetric.Volume)]
    [InlineData(CustomFuturesEventMetric.OpenInterest)]
    [InlineData(CustomFuturesEventMetric.OpenInterestOrVolume)]
    [InlineData(CustomFuturesEventMetric.OpenInterestAndVolume)]
    public void REQ_CustomFutures_AC04_event_rollover_days_of_higher(CustomFuturesEventMetric metric)
    {
        var cfg = new ContinuousFuturesConfig
        {
            RootSymbol = "TX",
            ContractMonths = [3],
            RolloverRuleType = CustomRolloverRuleKind.DaysBeforeExpiry,
            RolloverTime = new TimeOnly(13, 30),
            RolloverMode = CustomFuturesRolloverMode.Event,
            DaysOfHigher = 2,
            EventMetric = metric,
        };
        var current = new[]
        {
            new CustomFuturesDailyMetrics(100, 50),
            new CustomFuturesDailyMetrics(90, 40),
        };
        var next = new[]
        {
            new CustomFuturesDailyMetrics(110, 55),
            new CustomFuturesDailyMetrics(120, 60),
        };
        Assert.True(CustomFuturesRolloverEngine.EventRolloverTriggered(current, next, cfg));
    }

    [Fact]
    public void REQ_CustomFutures_AC05_nth_nearest_contract_rank()
    {
        var contracts = new[]
        {
            new CustomFuturesUnderlyingContract("TX-202603", "202603", 2026, 3),
            new CustomFuturesUnderlyingContract("TX-202606", "202606", 2026, 6),
            new CustomFuturesUnderlyingContract("TX-202609", "202609", 2026, 9),
        };
        var second = CustomFuturesRolloverEngine.ApplyContractRank(contracts, 2);
        Assert.Single(second);
        Assert.Equal("202606", second[0].ExpiryYyyyMm);
    }

    [Fact]
    public void REQ_CustomFutures_AC06_auto_encoded_symbol_code_updates_with_settings()
    {
        var symbol = new SymbolDefinition
        {
            Symbol = "TX_CONT",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 200,
            Currency = "TWD",
            IsContinuous = true,
            SymbolRoot = "TX",
            StorageSourceId = "custom",
            ContinuousConfig = new ContinuousFuturesConfig
            {
                RootSymbol = "TX",
                ContractMonths = [3, 6, 9, 12],
                ContractMonthLetters = ["H", "M", "U", "Z"],
                RolloverRuleType = CustomRolloverRuleKind.DaysBeforeExpiry,
                RolloverTime = new TimeOnly(13, 30),
                RolloverMode = CustomFuturesRolloverMode.Time,
                TradingDaysPriorToExpiration = 2,
                ContractRankNearest = 1,
                BackAdjustmentMode = ContinuousBackAdjustmentMode.Difference,
            },
        };
        var line = CustomFuturesSymbolCodeEncoder.Encode(symbol);
        Assert.Contains("root=TX", line, StringComparison.Ordinal);
        Assert.Contains("adj=AbsoluteDifference", line, StringComparison.Ordinal);
        var updated = symbol with
        {
            ContinuousConfig = symbol.ContinuousConfig! with { ContractRankNearest = 2 },
        };
        Assert.NotEqual(line, CustomFuturesSymbolCodeEncoder.Encode(updated));
    }

    [Fact]
    public void REQ_CustomFutures_AC07_missing_underlying_contracts_warning()
    {
        var cfg = new ContinuousFuturesConfig
        {
            RootSymbol = "TX",
            ContractMonths = [3, 6],
            RolloverRuleType = CustomRolloverRuleKind.DaysBeforeExpiry,
            RolloverTime = new TimeOnly(13, 30),
        };
        var present = new[] { new CustomFuturesUnderlyingContract("TX-202603", "202603", 2026, 3) };
        var missing = CustomFuturesUnderlyingMatcher.ComputeMissingExpirations(cfg, 2026, 2026, present);
        Assert.Contains("202606", missing);
        var diag = CustomFuturesStitchDiagnostics.Build(missing, ["TX-202603"]);
        Assert.Contains("Missing underlying", diag.WarningMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void REQ_CustomFutures_AC08_no_underlying_contracts_warning()
    {
        var diag = CustomFuturesStitchDiagnostics.Build(["202603"], []);
        Assert.Contains("No underlying contracts", diag.WarningMessage, StringComparison.OrdinalIgnoreCase);
    }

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

        throw new InvalidOperationException("Repo root not found.");
    }
}