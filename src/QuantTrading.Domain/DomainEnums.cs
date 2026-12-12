namespace QuantTrading.Domain;

public enum AssetClass
{
    Unknown = 0,
    Future = 1,
    Option = 2,
    Stock = 3,
    Index = 4,
}

public enum OrderSide
{
    Unknown = 0,
    Buy = 1,
    Sell = 2,
}

public enum OrderType
{
    Unknown = 0,
    Market = 1,
    Limit = 2,
}

public enum TimeInForce
{
    Unknown = 0,
    Day = 1,
    GoodTillCanceled = 2,
    ImmediateOrCancel = 3,
    FillOrKill = 4,
}

public enum OrderStatus
{
    Initialized = 0,
    Submitted = 1,
    Accepted = 2,
    PartiallyFilled = 3,
    Filled = 4,
    PendingCancel = 5,
    Canceled = 6,
    Rejected = 7,
    PendingUpdate = 8,
    CancelRejected = 9,
    UpdateRejected = 10,
    Unknown = 11,
    /// <summary>REQ-002: order sent, awaiting broker acknowledgement.</summary>
    PendingSubmit = 12,
    /// <summary>REQ-002: locally denied before broker call.</summary>
    Denied = 13,
    /// <summary>REQ-002: session ended with working quantity.</summary>
    Expired = 14,
}

public enum AggressorSide
{
    Unknown = 0,
    Buy = 1,
    Sell = 2,
}

public enum PositionSide
{
  Net = 0,
  Long = 1,
  Short = 2,
}

public enum MarketDataType
{
    Unknown = 0,
    Quote = 1,
    Trade = 2,
    Bar = 3,
    OrderBook = 4,
}

public enum StrategyLogLevel
{
    Debug = 0,
    Information = 1,
    Warning = 2,
    Error = 3,
}

public enum OrderEventKind
{
    Initialized = 0,
    Submitted = 1,
    Accepted = 2,
    Rejected = 3,
    PartiallyFilled = 4,
    Filled = 5,
    CancelRequested = 6,
    Canceled = 7,
    CancelRejected = 8,
    UpdateRequested = 9,
    Updated = 10,
    UpdateRejected = 11,
    Unknown = 12,
    Reconciled = 13,
}

public enum PositionEventKind
{
    Opened = 0,
    Changed = 1,
    Closed = 2,
}

public enum MarketDataEventKind
{
    QuoteReceived = 0,
    TradeReceived = 1,
    BarUpdated = 2,
    BarClosed = 3,
    OrderBookSnapshotReceived = 4,
    OrderBookDeltaReceived = 5,
    DataGapDetected = 6,
    SubscriptionChanged = 7,
    ConnectionChanged = 8,
}

public enum LiquidityFlag
{
    Unknown = 0,
    Maker = 1,
    Taker = 2,
}

public enum RolloverPolicyKind
{
    TradingDaysBeforeExpiry = 0,
}