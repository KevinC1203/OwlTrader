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
    int BrokerStatus);