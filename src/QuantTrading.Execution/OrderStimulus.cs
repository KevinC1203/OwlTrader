namespace QuantTrading.Execution;

public enum OrderStimulus
{
    LocalValidationFailed = 0,
    SubmittedToBroker = 1,
    BrokerAccepted = 2,
    BrokerRejected = 3,
    FillQuantityApplied = 4,
    CancelRequested = 5,
    CancelSucceeded = 6,
    CancelFailed = 7,
    DisconnectedOrTimeout = 8,
    SessionExpired = 9,
    RemainderCanceled = 10,
    ReconciledFromUnknown = 11,
    ReconciliationOutcomeApplied = 12,
    ModifyRequested = 13,
    ModifySucceeded = 14,
    ModifyFailed = 15,
}