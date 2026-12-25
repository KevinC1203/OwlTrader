namespace QuantTrading.Charts.Tests;

using QuantTrading.Charts.Settings;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class SymbolSettingsLiveResolutionTests
{
    [Fact]
    public void REQ_SymbolSettings_AC08_ContinuousSymbol_ResolvesOutrightForLiveOrders()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
        var instruments = Path.Combine(root, "config", "instruments.taifex.json");
        var taifex = TaifexContractRollover.Load(instruments, holidays);
        var customPath = Path.Combine(Path.GetTempPath(), $"owl-symbols-live-{Guid.NewGuid():N}.json");
        var store = new SymbolSettingsStore(root, instruments, holidays, taifex, customPath);

        var txCont = new SymbolDefinition
        {
            Symbol = "TX_CONT",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 200,
            Currency = "TWD",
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

        store.SaveCustom(txCont);
        var active = store.CreateContinuousResolver().ResolveActiveContract(txCont, DateTimeOffset.UtcNow);
        Assert.StartsWith("TX-", active.OutrightInstrumentId, StringComparison.Ordinal);
        Assert.Equal(6, active.ExpiryYyyyMm.Length);
        File.Delete(customPath);
    }
}