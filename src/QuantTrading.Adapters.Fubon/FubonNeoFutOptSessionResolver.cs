namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Abstractions;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.TradingCalendar;

public enum FubonSessionOverrideKind
{
    Auto = 0,
    Day = 1,
    Night = 2,
}

public sealed record FutOptSessionResolveResult(
    FutOptMarketType MarketType,
    bool Accepted,
    string? RejectionMessage);

/// <summary>TAIFEX order-acceptance windows for Fubon FutOptMarketType selection (REQ-002 / Fubon Neo 2.5).</summary>
public static class FubonNeoFutOptSessionResolver
{
    private static readonly TimeOnly IndexDayOpen = new(8, 30);
    private static readonly TimeOnly IndexDayClose = new(13, 45);
    private static readonly TimeOnly IndexNightOpen = new(14, 50);
    private static readonly TimeOnly IndexNightClose = new(5, 0);

    private static readonly TimeOnly StockFutureNightOpen = new(17, 15);

    private static readonly HashSet<string> IndexProductCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "TX", "MTX", "MXF", "TMF", "FITX",
    };

    public static FubonSessionOverrideKind ParseOverride(IReadOnlyDictionary<string, string>? tags)
    {
        if (tags is null || !tags.TryGetValue(FubonOrderTags.SessionOverride, out var raw))
        {
            return FubonSessionOverrideKind.Auto;
        }

        return raw.Trim().ToUpperInvariant() switch
        {
            "DAY" or "日盤" => FubonSessionOverrideKind.Day,
            "NIGHT" or "夜盤" => FubonSessionOverrideKind.Night,
            _ => FubonSessionOverrideKind.Auto,
        };
    }

    public static FutOptSessionResolveResult Resolve(
        InstrumentId instrumentId,
        DateTime taipeiLocal,
        IInstrumentSpecificationSource? specifications,
        FubonSessionOverrideKind sessionOverride)
    {
        var asset = InstrumentAssetClassifier.Classify(instrumentId);
        var productCode = ResolveProductCode(instrumentId);
        var isStockSingleFuture = IsStockStyleFuture(productCode, specifications);

        if (sessionOverride == FubonSessionOverrideKind.Day)
        {
            var market = asset == AssetClass.Option ? FutOptMarketType.Option : FutOptMarketType.Future;
            return new FutOptSessionResolveResult(market, Accepted: true, null);
        }

        if (sessionOverride == FubonSessionOverrideKind.Night)
        {
            if (isStockSingleFuture && specifications is not null
                && !ProductSupportsNight(specifications, instrumentId))
            {
                return Reject("此商品不支援夜盤委託。");
            }

            var market = asset == AssetClass.Option ? FutOptMarketType.OptionNight : FutOptMarketType.FutureNight;
            return new FutOptSessionResolveResult(market, Accepted: true, null);
        }

        var time = TimeOnly.FromDateTime(taipeiLocal);
        if (IsInWindow(time, IndexDayOpen, IndexDayClose))
        {
            var market = asset == AssetClass.Option ? FutOptMarketType.Option : FutOptMarketType.Future;
            return new FutOptSessionResolveResult(market, Accepted: true, null);
        }

        if (isStockSingleFuture)
        {
            if (!ProductSupportsNight(specifications, instrumentId))
            {
                return Reject("目前不在日盤委託接受時段（08:30–13:45），且此商品不支援夜盤。");
            }

            if (IsStockFutureNightAcceptance(time))
            {
                var market = asset == AssetClass.Option ? FutOptMarketType.OptionNight : FutOptMarketType.FutureNight;
                return new FutOptSessionResolveResult(market, Accepted: true, null);
            }

            return Reject("目前不在股票期貨委託接受時段（日盤 08:30–13:45；夜盤 17:15–次日 05:00）。");
        }

        if (IsInNightWindow(time, IndexNightOpen, IndexNightClose))
        {
            var market = asset == AssetClass.Option ? FutOptMarketType.OptionNight : FutOptMarketType.FutureNight;
            return new FutOptSessionResolveResult(market, Accepted: true, null);
        }

        return Reject("目前不在期貨／選擇權委託接受時段（日盤 08:30–13:45；夜盤 14:50–次日 05:00）。可於下單匣指定盤別覆寫。");
    }

    private static FutOptSessionResolveResult Reject(string message) =>
        new(FutOptMarketType.UnDefined, Accepted: false, message);

    private static bool IsStockStyleFuture(string productCode, IInstrumentSpecificationSource? specifications)
    {
        if (IndexProductCodes.Contains(productCode))
        {
            return false;
        }

        if (specifications is TaifexInstrumentSpecificationSource taifex)
        {
            return taifex.TryGetSupportsNightSession(productCode, out var night) && night;
        }

        return false;
    }

    private static bool ProductSupportsNight(IInstrumentSpecificationSource? specifications, InstrumentId instrumentId)
    {
        if (specifications is TaifexInstrumentSpecificationSource taifex)
        {
            var product = ResolveProductCode(instrumentId);
            return taifex.TryGetSupportsNightSession(product, out var night) && night;
        }

        return true;
    }

    private static string ResolveProductCode(InstrumentId instrumentId)
    {
        var value = instrumentId.Value;
        var dash = value.IndexOf('-', StringComparison.Ordinal);
        return dash > 0 ? value[..dash] : value;
    }

    private static bool IsStockFutureNightAcceptance(TimeOnly time) =>
        IsInNightWindow(time, StockFutureNightOpen, IndexNightClose);

    private static bool IsInWindow(TimeOnly time, TimeOnly open, TimeOnly close) =>
        time >= open && time <= close;

    private static bool IsInNightWindow(TimeOnly time, TimeOnly open, TimeOnly close) =>
        open < close ? time >= open && time <= close : time >= open || time <= close;
}