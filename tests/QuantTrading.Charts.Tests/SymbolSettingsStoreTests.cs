namespace QuantTrading.Charts.Tests;

using QuantTrading.Charts.Settings;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class SymbolSettingsStoreTests
{
    [Fact]
    public void REQ_SymbolSettings_AC07_CustomCrud_PersistsToJson()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var temp = Path.Combine(Path.GetTempPath(), $"owl-symbols-{Guid.NewGuid():N}.json");
        var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
        var instruments = Path.Combine(root, "config", "instruments.taifex.json");
        var taifex = TaifexContractRollover.Load(instruments, holidays);
        var store = new SymbolSettingsStore(root, instruments, holidays, taifex, temp);

        var custom = new SymbolDefinition
        {
            Symbol = "TX_CONT",
            DisplayName = "台指連續",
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

        store.SaveCustom(custom);
        store.Reload();
        var loaded = store.GetRequired("TX_CONT");
        Assert.Equal(200m, loaded.BigPointValue);
        Assert.True(File.Exists(temp));

        store.DeleteCustom("TX_CONT");
        Assert.Null(store.TryGet("TX_CONT"));
        File.Delete(temp);
    }
}