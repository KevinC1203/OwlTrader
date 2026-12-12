namespace QuantTrading.Adapters.Example;

public static class ExampleCapabilities
{
    public const string ClientId = "example-sim";
    public const string Venue = "SIM";
    public const bool SupportsMarginQuery = true;
    public const bool SupportsSequenceGapDetection = false;
    public const int FilledHistoryMaxDays = 7;
    public const int ReportedOrderRatePerSecond = 100;
    public const int ReportedAccountQueryRatePerSecond = 100;
}