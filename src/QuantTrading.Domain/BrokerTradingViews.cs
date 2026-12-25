namespace QuantTrading.Domain;

public sealed record BrokerWorkingOrderSnapshot(
    string BrokerOrderKey,
    ClientOrderId? ClientOrderId,
    InstrumentId InstrumentId,
    OrderSide Side,
    string Type,
    decimal LeavesQuantity,
    decimal? LimitPrice,
    string Status,
    int BrokerStatus,
    string? OrderNo = null,
    string? MarketTypeDisplay = null,
    string? OrderTypeDisplay = null,
    string? PriceConditionDisplay = null,
    decimal? AfterLot = null,
    decimal? FilledLot = null,
    decimal? RemainingLot = null,
    string? LastTime = null,
    string? ErrorMessage = null,
    decimal? DisplayPrice = null);