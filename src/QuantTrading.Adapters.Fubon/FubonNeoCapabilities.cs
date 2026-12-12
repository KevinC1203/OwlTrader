namespace QuantTrading.Adapters.Fubon;

/// <summary>REQ-011 capability metadata for Fubon Neo futures integration.</summary>
public static class FubonNeoCapabilities
{
    public const string ClientId = "fubon-neo-futopt";

    public const string Venue = "TAIFEX-FUBON";

    public const bool SupportsMarginQuery = true;

    public const bool SupportsSequenceGapDetection = true;

    public const int FilledHistoryMaxDays = 2;

    public const int ReportedOrderRatePerSecond = 50;

    public const int ReportedAccountQueryRatePerSecond = 5;
}