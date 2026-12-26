namespace QuantTrading.Charts.Settings;

using System.Text.RegularExpressions;
using QuantTrading.Domain;

/// <summary>Fallback specs for import-list rows when Symbol Dictionary does not define the root.</summary>
public static partial class SymbolListImportDefaults
{
    [GeneratedRegex(@"^\d{4,6}$")]
    private static partial Regex StockSymbolPattern();

    public static SymbolDefinition ApplyWhenDictionaryMissing(SymbolDefinition symbol, SymbolDictionaryEntry? dictionaryEntry)
    {
        if (dictionaryEntry is not null)
        {
            return symbol;
        }

        if (symbol.BigPointValue > 0 && symbol.MinMovement > 0 && symbol.PriceScaleDenominator > 0 && symbol.Sessions.Count > 0)
        {
            return symbol;
        }

        if (IsLikelyTwseStock(symbol.Symbol))
        {
            return symbol with
            {
                AssetClass = SymbolAssetClass.Stock,
                Exchange = string.IsNullOrWhiteSpace(symbol.Exchange) ? "TWSE" : symbol.Exchange,
                PriceScaleDenominator = 100,
                MinMovement = 1,
                BigPointValue = 1m,
                Currency = string.IsNullOrWhiteSpace(symbol.Currency) ? "TWD" : symbol.Currency,
                SessionTimeZone = string.IsNullOrWhiteSpace(symbol.SessionTimeZone) ? "Asia/Taipei" : symbol.SessionTimeZone,
                Sessions = symbol.Sessions.Count > 0 ? symbol.Sessions : TaiwanStockDaySessions(),
            };
        }

        return symbol with
        {
            AssetClass = SymbolAssetClass.Futures,
            Exchange = string.IsNullOrWhiteSpace(symbol.Exchange) ? "TAIFEX" : symbol.Exchange,
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 1m,
            Currency = string.IsNullOrWhiteSpace(symbol.Currency) ? "TWD" : symbol.Currency,
            SessionTimeZone = string.IsNullOrWhiteSpace(symbol.SessionTimeZone) ? "Asia/Taipei" : symbol.SessionTimeZone,
            Sessions = symbol.Sessions.Count > 0
                ? symbol.Sessions
                : SymbolDictionaryDefaults.TaiwanFutures()[0].Sessions,
        };
    }

    public static bool IsLikelyTwseStock(string symbol) =>
        StockSymbolPattern().IsMatch(symbol.Trim());

    private static IReadOnlyList<TradingSessionRule> TaiwanStockDaySessions() =>
    [
        new()
        {
            OpenDay = DayOfWeek.Monday,
            OpenTime = new TimeOnly(9, 0),
            CloseDay = DayOfWeek.Monday,
            CloseTime = new TimeOnly(13, 30),
            SessionEnd = true,
            Label = "現貨日盤",
        },
    ];
}