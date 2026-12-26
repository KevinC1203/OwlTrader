namespace QuantTrading.Charts.Settings;

using QuantTrading.Domain;

public static class SymbolDictionaryDefaults
{
    public static IReadOnlyList<SymbolDictionaryEntry> TaiwanFutures() =>
    [
        Entry("TX", "台指", 200, prefix: "TXF"),
        Entry("TXF", "台指期貨", 200, prefix: "TXF"),
        Entry("MTX", "小台", 50, prefix: "MXF"),
        Entry("MXF", "小台期貨", 50, prefix: "MXF"),
        Entry("TMF", "微台", 10, prefix: "TMF"),
        Entry("TE", "電子", 4000, exchange: "TAIFEX", prefix: "EXF"),
        Entry("EXF", "電子期貨", 4000, prefix: "EXF"),
        Entry("TF", "金融", 1000, prefix: "FXF"),
        Entry("FXF", "金融期貨", 1000, prefix: "FXF"),
    ];

    private static SymbolDictionaryEntry Entry(
        string root,
        string? displayName,
        decimal pointValue,
        string exchange = "TAIFEX",
        string? prefix = null) =>
        new()
        {
            SymbolRoot = root,
            DisplayName = displayName,
            Exchange = exchange,
            Currency = "TWD",
            AssetClass = SymbolAssetClass.Futures,
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = pointValue,
            SessionTimeZone = "Asia/Taipei",
            Sessions = TaifexDefaultSessions(),
            ContractCodePrefix = prefix,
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