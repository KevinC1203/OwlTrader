namespace QuantTrading.Charts.Settings;

using QuantTrading.Domain;

public static class SymbolDictionaryDefaults
{
    public static IReadOnlyList<SymbolDictionaryEntry> TaiwanFutures() =>
    [
        Canonical("TX", "台指", 200),
        Broker("TXF", "台指期貨", 200, "TXF"),
        Canonical("MTX", "小台", 50),
        Broker("MXF", "小台期貨", 50, "MXF"),
        Broker("TMF", "微台期貨", 10, "TMF"),
        Broker("EXF", "電子期貨", 4000, "EXF"),
        Entry("TE", "電子", 4000, exchange: "TAIFEX", prefix: "EXF", scheme: FuturesMonthCodeScheme.TaifexAToL, year: FuturesYearFormat.FourDigit),
        Broker("FXF", "金融期貨", 1000, "FXF"),
        Entry("TF", "金融", 1000, prefix: "FXF", scheme: FuturesMonthCodeScheme.TaifexAToL, year: FuturesYearFormat.FourDigit),
        ..InternationalFutures(),
    ];

    private static IEnumerable<SymbolDictionaryEntry> InternationalFutures() =>
    [
        Entry("ES", "S&P 500 E-mini", 50, exchange: "CME", currency: "USD", scheme: FuturesMonthCodeScheme.CmeFToZ, year: FuturesYearFormat.TwoDigit),
        Entry("NQ", "Nasdaq E-mini", 20, exchange: "CME", currency: "USD", scheme: FuturesMonthCodeScheme.CmeFToZ, year: FuturesYearFormat.TwoDigit),
        Entry("YM", "Dow E-mini", 5, exchange: "CBOT", currency: "USD", scheme: FuturesMonthCodeScheme.CmeFToZ, year: FuturesYearFormat.TwoDigit),
        Entry("RTY", "Russell E-mini", 50, exchange: "CME", currency: "USD", scheme: FuturesMonthCodeScheme.CmeFToZ, year: FuturesYearFormat.TwoDigit),
        Entry("GC", "Gold", 100, exchange: "COMEX", currency: "USD", scheme: FuturesMonthCodeScheme.CmeFToZ, year: FuturesYearFormat.TwoDigit),
        Entry("CL", "Crude Oil", 1000, exchange: "NYMEX", currency: "USD", scheme: FuturesMonthCodeScheme.CmeFToZ, year: FuturesYearFormat.TwoDigit),
    ];

    private static SymbolDictionaryEntry Canonical(string root, string? displayName, decimal pointValue) =>
        Entry(root, displayName, pointValue, scheme: FuturesMonthCodeScheme.TaifexAToL, year: FuturesYearFormat.FourDigit);

    private static SymbolDictionaryEntry Broker(string root, string? displayName, decimal pointValue, string prefix) =>
        Entry(
            root,
            displayName,
            pointValue,
            prefix: prefix,
            scheme: FuturesMonthCodeScheme.TaifexAToL,
            year: FuturesYearFormat.OneDigit);

    private static SymbolDictionaryEntry Entry(
        string root,
        string? displayName,
        decimal pointValue,
        string exchange = "TAIFEX",
        string currency = "TWD",
        string? prefix = null,
        FuturesMonthCodeScheme scheme = FuturesMonthCodeScheme.Auto,
        FuturesYearFormat year = FuturesYearFormat.Auto) =>
        new()
        {
            SymbolRoot = root,
            DisplayName = displayName,
            Exchange = exchange,
            Currency = currency,
            AssetClass = SymbolAssetClass.Futures,
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = pointValue,
            SessionTimeZone = exchange.Equals("TAIFEX", StringComparison.OrdinalIgnoreCase) ? "Asia/Taipei" : "America/Chicago",
            Sessions = exchange.Equals("TAIFEX", StringComparison.OrdinalIgnoreCase) ? TaifexDefaultSessions() : [],
            ContractCodePrefix = prefix,
            MonthCodeScheme = scheme,
            YearFormat = year,
        };

    private static IReadOnlyList<TradingSessionRule> TaifexDefaultSessions() =>
    [
        new()
        {
            OpenDay = DayOfWeek.Monday,
            OpenTime = new TimeOnly(8, 45),
            CloseDay = DayOfWeek.Monday,
            CloseTime = new TimeOnly(13, 45),
            SessionEnd = true,
            Label = "日盤",
        },
        new()
        {
            OpenDay = DayOfWeek.Monday,
            OpenTime = new TimeOnly(15, 0),
            CloseDay = DayOfWeek.Tuesday,
            CloseTime = new TimeOnly(5, 0),
            SessionEnd = false,
            Label = "夜盤",
        },
    ];
}