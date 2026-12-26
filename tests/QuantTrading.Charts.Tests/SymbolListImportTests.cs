namespace QuantTrading.Charts.Tests;

using QuantTrading.Charts.Settings;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class SymbolListImportTests
{
    private static SymbolSettingsStore CreateStore(string? tempCustomPath = null)
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var temp = tempCustomPath ?? Path.Combine(Path.GetTempPath(), $"owl-import-{Guid.NewGuid():N}.json");
        var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
        var instruments = Path.Combine(root, "config", "instruments.taifex.json");
        var taifex = TaifexContractRollover.Load(instruments, holidays);
        return new SymbolSettingsStore(root, instruments, holidays, taifex, temp);
    }

    [Fact]
    public void REQ_QuoteManager_AC14_import_list_stock_gets_valid_specs_without_dictionary()
    {
        var temp = Path.Combine(Path.GetTempPath(), $"owl-import-{Guid.NewGuid():N}.json");
        var store = CreateStore(temp);
        var count = store.ImportSymbolList(
        [
            new SymbolListImportRow { SymbolName = "2330", DataSource = "custom" },
            new SymbolListImportRow { SymbolName = "8888", DataSource = "fubon" },
            new SymbolListImportRow { SymbolName = "0050", DataSource = "custom" },
        ]);
        Assert.Equal(3, count);
        var tw = store.GetRequired("2330");
        Assert.Equal(SymbolAssetClass.Stock, tw.AssetClass);
        Assert.Equal("TWSE", tw.Exchange);
        Assert.Equal(1m, tw.BigPointValue);
        Assert.Equal(100, tw.PriceScaleDenominator);
        var etf = store.GetRequired("0050");
        Assert.Equal("TWSE", etf.Exchange);
        File.Delete(temp);
    }

    [Fact]
    public void REQ_QuoteManager_AC19_import_list_rejects_unknown_data_source()
    {
        var temp = Path.Combine(Path.GetTempPath(), $"owl-import-{Guid.NewGuid():N}.json");
        var store = CreateStore(temp);
        var ex = Assert.Throws<InvalidDataException>(() =>
            store.ImportSymbolList(
            [
                new SymbolListImportRow { SymbolName = "2330", DataSource = "bogus" },
            ]));
        Assert.Contains("not supported", ex.Message, StringComparison.OrdinalIgnoreCase);
        File.Delete(temp);
    }

    [Fact]
    public void REQ_QuoteManager_AC20_import_list_rejects_invalid_symbol_characters()
    {
        var temp = Path.Combine(Path.GetTempPath(), $"owl-import-{Guid.NewGuid():N}.json");
        var store = CreateStore(temp);
        var ex = Assert.Throws<InvalidDataException>(() =>
            store.ImportSymbolList(
            [
                new SymbolListImportRow { SymbolName = "TX;FA7", DataSource = "custom" },
            ]));
        Assert.Contains(';', ex.Message);
        File.Delete(temp);
    }

    [Fact]
    public void REQ_QuoteManager_AC21_import_list_rejects_invalid_default_data_source()
    {
        var temp = Path.Combine(Path.GetTempPath(), $"owl-import-{Guid.NewGuid():N}.json");
        var store = CreateStore(temp);
        Assert.Throws<InvalidDataException>(() =>
            store.ImportSymbolList(
            [
                new SymbolListImportRow { SymbolName = "2330" },
            ],
                defaultSourceId: "unknown-slot"));
        File.Delete(temp);
    }

    [Fact]
    public void REQ_QuoteManager_AC15_import_list_is_atomic_on_validation_failure()
    {
        var temp = Path.Combine(Path.GetTempPath(), $"owl-import-{Guid.NewGuid():N}.json");
        var store = CreateStore(temp);
        Assert.Null(store.TryGet("MXFK7"));
        Assert.Throws<InvalidDataException>(() =>
            store.ImportSymbolList(
            [
                new SymbolListImportRow { SymbolName = "MXFK7", DataSource = "custom", SymbolRoot = "MXF" },
                new SymbolListImportRow { SymbolName = "MTX", DataSource = "custom" },
            ]));
        Assert.Null(store.TryGet("MXFK7"));
        File.Delete(temp);
    }

    [Fact]
    public void REQ_QuoteManager_AC16_import_list_rejects_storage_source_change()
    {
        var temp = Path.Combine(Path.GetTempPath(), $"owl-import-{Guid.NewGuid():N}.json");
        var store = CreateStore(temp);
        store.SaveCustom(new SymbolDefinition
        {
            Symbol = "MXFA7",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 50,
            Currency = "TWD",
            StorageSourceId = CatalogDataSourceIds.Fubon,
            SymbolRoot = "MXF",
        });
        var ex = Assert.Throws<InvalidDataException>(() =>
            store.ImportSymbolList(
            [
                new SymbolListImportRow { SymbolName = "MXFA7", DataSource = "taifex", SymbolRoot = "MXF" },
            ]));
        Assert.Contains("fubon", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("taifex", ex.Message, StringComparison.OrdinalIgnoreCase);
        var unchanged = store.GetRequired("MXFA7");
        Assert.Equal(CatalogDataSourceIds.Fubon, unchanged.StorageSourceId);
        File.Delete(temp);
    }

    [Fact]
    public void REQ_QuoteManager_AC17_built_in_symbols_resolve_taifex_storage_source_id()
    {
        var store = CreateStore(Path.Combine(Path.GetTempPath(), $"owl-import-{Guid.NewGuid():N}.json"));
        foreach (var symbol in new[] { "MTX", "TX", "TMF" })
        {
            var def = store.GetRequired(symbol);
            Assert.True(def.IsBuiltIn);
            Assert.Equal(CatalogDataSourceIds.Taifex, def.StorageSourceId);
        }
    }
}