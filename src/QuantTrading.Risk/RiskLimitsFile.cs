namespace QuantTrading.Risk;

using System.Text.Json;

public static class RiskLimitsFile
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static RiskLimitsDocument LoadRequired(string path)
    {
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"Risk limits file not found: {path}");
        }

        var json = File.ReadAllText(path);
        var doc = JsonSerializer.Deserialize<RiskLimitsDocument>(json, JsonOptions)
            ?? throw new InvalidDataException($"Invalid risk limits JSON: {path}");
        doc.ValidateOrThrow();
        return doc;
    }

    public static RiskLimits ToRiskLimits(this RiskLimitsDocument doc) =>
        new()
        {
            MaxNetPosition = doc.MaxNetPositionLots,
            MaxOrderQuantity = doc.MaxOrderLots,
            StaleQuoteSecondsDay = doc.StaleQuoteSecondsDay,
            StaleQuoteSecondsNight = doc.StaleQuoteSecondsNight,
            OrderRatePerSecond = doc.OrderRatePerSecond,
            MarginUtilizationMaxPct = doc.MarginUtilizationMaxPct,
            MaxDailyLossTwd = doc.MaxDailyLossTwd,
            LimitPriceDeviationTicks = doc.LimitPriceDeviationTicks,
            KillSwitchAutoFlatten = doc.KillSwitch.AutoFlatten,
        };
}

public sealed class RiskLimitsDocument
{
    public string? Version { get; init; }

    public decimal MaxNetPositionLots { get; init; }

    public decimal MaxOrderLots { get; init; }

    public decimal MaxDailyLossTwd { get; init; }

    public int StaleQuoteSecondsDay { get; init; }

    public int StaleQuoteSecondsNight { get; init; }

    public decimal OrderRatePerSecond { get; init; }

    public int LimitPriceDeviationTicks { get; init; }

    public int MarginPollIntervalSeconds { get; init; }

    public decimal MarginUtilizationMaxPct { get; init; }

    public RejectMessagesDocument? RejectMessages { get; init; }

    public KillSwitchDocument KillSwitch { get; init; } = new();

    public void ValidateOrThrow()
    {
        if (string.IsNullOrWhiteSpace(Version))
        {
            throw new InvalidDataException("risk limits: version is required.");
        }

        if (MaxNetPositionLots <= 0 || MaxOrderLots <= 0)
        {
            throw new InvalidDataException("risk limits: position and order lot limits must be positive.");
        }

        if (StaleQuoteSecondsDay <= 0 || StaleQuoteSecondsNight <= 0)
        {
            throw new InvalidDataException("risk limits: stale quote seconds must be positive.");
        }

        if (MarginPollIntervalSeconds < 5)
        {
            throw new InvalidDataException("risk limits: marginPollIntervalSeconds must be at least 5.");
        }
    }
}

public sealed class RejectMessagesDocument
{
    public List<string>? Confirmed { get; init; }
}

public sealed class KillSwitchDocument
{
    public bool AutoFlatten { get; init; }
}