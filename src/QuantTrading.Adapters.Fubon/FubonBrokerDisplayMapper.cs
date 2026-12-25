namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;

public static class FubonBrokerDisplayMapper
{
    public static string MarketTypeLabel(FutOptMarketType marketType) =>
        marketType switch
        {
            FutOptMarketType.Future => "日盤",
            FutOptMarketType.FutureNight => "夜盤",
            FutOptMarketType.Option => "選日",
            FutOptMarketType.OptionNight => "選夜",
            _ => "-",
        };

    public static string StockMarketTypeLabel(MarketType marketType) =>
        marketType switch
        {
            MarketType.Common => "整股",
            MarketType.IntradayOdd => "零股",
            _ => "-",
        };

    public static string FutOptOrderTypeLabel(FutOptOrderType? orderType) =>
        orderType switch
        {
            FutOptOrderType.Auto => "自動",
            FutOptOrderType.New => "新倉",
            FutOptOrderType.Close => "平倉",
            FutOptOrderType.FdayTrade => "當沖",
            _ => "-",
        };

    public static string PriceTypeLabel(FutOptPriceType? priceType) =>
        priceType switch
        {
            FutOptPriceType.Limit => "限價",
            FutOptPriceType.Market => "市價",
            FutOptPriceType.RangeMarket => "範圍市價",
            FutOptPriceType.Reference => "參考",
            _ => "-",
        };

    public static string StockPriceTypeLabel(PriceType? priceType) =>
        priceType switch
        {
            PriceType.Limit => "限價",
            PriceType.Market => "市價",
            _ => "-",
        };

    public static string TimeInForceLabel(TimeInForce? tif) =>
        tif switch
        {
            FubonNeo.Sdk.TimeInForce.Rod => "ROD",
            FubonNeo.Sdk.TimeInForce.Ioc => "IOC",
            FubonNeo.Sdk.TimeInForce.Fok => "FOK",
            _ => "-",
        };
}