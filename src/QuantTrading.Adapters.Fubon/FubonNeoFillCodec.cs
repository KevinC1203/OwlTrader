namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Domain;

public static class FubonNeoFillCodec
{
    public static Fill ToDomainFill(FutOptFilledData data, AccountId accountId, Func<UtcNanoseconds> clock)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (string.IsNullOrWhiteSpace(data.symbol) || string.IsNullOrWhiteSpace(data.expiryDate))
        {
            throw new InvalidOperationException("Fubon fill is missing symbol or expiryDate.");
        }

        var instrument = FubonNeoInstrumentCodec.FromBrokerSymbol(data.symbol, data.expiryDate);
        var qty = new Quantity(data.filledLot);
        var price = new Price((decimal)data.filledPrice);
        var now = clock();

        _ = accountId;
        return new Fill
        {
            FillId = new FillId(BuildDeduplicationKey(data)),
            OrderId = new OrderId(data.userDef ?? string.Empty),
            InstrumentId = instrument,
            Side = data.buySell == BsAction.Buy ? OrderSide.Buy : OrderSide.Sell,
            Quantity = qty,
            Price = price,
            Commission = Money.Zero,
            Currency = "TWD",
            EventTimestamp = now,
            ReceiveTimestamp = now,
            VenueExecutionId = data.filledNo,
        };
    }

    public static string BuildDeduplicationKey(FutOptFilledData data) =>
        $"{data.date}|{data.branchNo}|{data.account}|{data.orderNo}|{data.filledNo}";
}