namespace QuantTrading.Charts.Tests;

using QuantTrading.Charts.Settings;
using QuantTrading.Domain;

public sealed class SymbolDictionaryFormatPersistenceTests
{
    [Fact]
    public void REQ_SymbolDictionary_AC01_persistence_round_trips_snake_case_format_fields()
    {
        var path = Path.Combine(Path.GetTempPath(), $"owl-dict-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{"Version":"1","Entries":[]}""");
            var store = new SymbolDictionaryStore(Path.GetTempPath(), path);
            store.Save(new SymbolDictionaryEntry
            {
                SymbolRoot = "TXF",
                Exchange = "TAIFEX",
                BigPointValue = 200,
                MonthCodeScheme = FuturesMonthCodeScheme.TaifexAToL,
                YearFormat = FuturesYearFormat.OneDigit,
                ContractCodePrefix = "TXF",
            });

            var reloaded = new SymbolDictionaryStore(Path.GetTempPath(), path);
            var entry = reloaded.TryGet("TXF");
            Assert.NotNull(entry);
            Assert.Equal(FuturesMonthCodeScheme.TaifexAToL, entry.MonthCodeScheme);
            Assert.Equal(FuturesYearFormat.OneDigit, entry.YearFormat);
            var json = File.ReadAllText(path);
            Assert.Contains("taifex_a_to_l", json, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("one_digit", json, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}