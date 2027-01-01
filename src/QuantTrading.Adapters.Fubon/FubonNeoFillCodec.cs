namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Abstractions;
using QuantTrading.Domain;

public static class FubonNeoFillCodec
{
    private static readonly TimeZoneInfo Taipei =
        TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");

    public static Fill ToDomainFill(
        FutOptFilledData data,
        AccountId accountId,
        Func<UtcNanoseconds> clock,
        IInstrumentSpecificationSource? specifications = null,
        OrderId? trackedOrderId = null,
        InstrumentId? trackedInstrumentId = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (string.IsNullOrWhiteSpace(data.symbol) || string.IsNullOrWhiteSpace(data.expiryDate))
        {
            throw new InvalidOperationException("Fubon fill is missing symbol or expiryDate.");
        }

        var instrument = trackedInstrumentId ?? ResolveFutOptInstrument(data, specifications);
        var orderId = trackedOrderId ?? ResolveOrderId(data.userDef, data.orderNo);
        var qty = new Quantity(data.filledLot);
        var price = new Price((decimal)data.filledPrice);
        var eventTime = TryParseFillTimestamp(data.date, data.filledTime, clock);

        _ = accountId;
        return new Fill
        {
            FillId = new FillId(BuildDeduplicationKey(data)),
            OrderId = orderId,
            InstrumentId = instrument,
            Side = data.buySell == BsAction.Buy ? OrderSide.Buy : OrderSide.Sell,
            Quantity = qty,
            Price = price,
            Commission = Money.Zero,
            Currency = "TWD",
            EventTimestamp = eventTime,
            ReceiveTimestamp = clock(),
            VenueExecutionId = data.filledNo,
        };
    }

    private static InstrumentId ResolveFutOptInstrument(
        FutOptFilledData data,
        IInstrumentSpecificationSource? specifications)
    {
        if (!string.IsNullOrWhiteSpace(data.symbolLeg2))
        {
            if (!string.IsNullOrWhiteSpace(data.expiryDateLeg2))
            {
                return FubonNeoInstrumentCodec.FromBrokerSpreadSymbol(
                    data.symbol!,
                    data.expiryDate!,
                    data.symbolLeg2,
                    data.expiryDateLeg2,
                    specifications);
            }

            var leg1 = FubonNeoInstrumentCodec.FromBrokerSymbol(data.symbol!, data.expiryDate!, specifications);
            return new InstrumentId($"{leg1.Value}/{data.symbolLeg2.Trim()}");
        }

        return FubonNeoInstrumentCodec.FromBrokerSymbol(data.symbol!, data.expiryDate!, specifications);
    }

    public static Fill ToDomainFill(
        FilledData data,
        AccountId accountId,
        Func<UtcNanoseconds> clock,
        OrderId? trackedOrderId = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (string.IsNullOrWhiteSpace(data.stockNo))
        {
            throw new InvalidOperationException("Fubon stock fill is missing stockNo.");
        }

        var orderId = trackedOrderId ?? ResolveOrderId(data.userDef, data.orderNo);
        var qty = new Quantity(data.filledQty);
        var price = new Price((decimal)data.filledPrice);
        var eventTime = TryParseFillTimestamp(data.date, data.filledTime, clock);

        _ = accountId;
        return new Fill
        {
            FillId = new FillId(BuildStockDeduplicationKey(data)),
            OrderId = orderId,
            InstrumentId = new InstrumentId(data.stockNo),
            Side = data.buySell == BsAction.Buy ? OrderSide.Buy : OrderSide.Sell,
            Quantity = qty,
            Price = price,
            Commission = Money.Zero,
            Currency = "TWD",
            EventTimestamp = eventTime,
            ReceiveTimestamp = clock(),
            VenueExecutionId = data.filledNo,
        };
    }

    private static OrderId ResolveOrderId(string? userDef, string? orderNo)
    {
        if (!string.IsNullOrWhiteSpace(userDef))
        {
            return new OrderId(userDef.Trim());
        }

        if (!string.IsNullOrWhiteSpace(orderNo))
        {
            return new OrderId($"broker:{orderNo.Trim()}");
        }

        throw new InvalidOperationException("Fubon fill is missing both userDef and orderNo.");
    }

    public static string BuildDeduplicationKey(FutOptFilledData data) =>
        $"{data.date}|{data.branchNo}|{data.account}|{data.orderNo}|{data.filledNo}";

    public static string BuildStockDeduplicationKey(FilledData data) =>
        $"{data.date}|{data.branchNo}|{data.account}|{data.orderNo}|{data.filledNo}";

    private static UtcNanoseconds TryParseFillTimestamp(string? date, string? filledTime, Func<UtcNanoseconds> clock)
    {
        if (string.IsNullOrWhiteSpace(date) || string.IsNullOrWhiteSpace(filledTime))
        {
            return clock();
        }

        var normalizedDate = date.Replace("/", string.Empty, StringComparison.Ordinal).Trim();
        if (normalizedDate.Length == 8
            && DateOnly.TryParseExact(normalizedDate, "yyyyMMdd", out var d8))
        {
            if (TryCombine(d8, filledTime, out var utc8))
            {
                return utc8;
            }
        }

        if (DateOnly.TryParseExact(date.Trim(), "yyyy/MM/dd", out var dSlash)
            && TryCombine(dSlash, filledTime, out var utcSlash))
        {
            return utcSlash;
        }

        return clock();
    }

    private static bool TryCombine(DateOnly date, string filledTime, out UtcNanoseconds utc)
    {
        utc = default;
        var parts = filledTime.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2
            || !int.TryParse(parts[0], out var hour)
            || !int.TryParse(parts[1], out var minute))
        {
            return false;
        }

        var second = parts.Length >= 3 && int.TryParse(parts[2], out var s) ? s : 0;
        var local = new DateTime(date.Year, date.Month, date.Day, hour, minute, second, DateTimeKind.Unspecified);
        var offset = new DateTimeOffset(local, Taipei.GetUtcOffset(local));
        utc = new UtcNanoseconds(offset.ToUnixTimeMilliseconds() * 1_000_000L);
        return true;
    }
}