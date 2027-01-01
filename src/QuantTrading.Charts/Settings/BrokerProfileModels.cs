namespace QuantTrading.Charts.Settings;

public static class BrokerAdapterKinds
{
    public const string FubonNeo = "fubon-neo";

    public const string PaperTrader = "paper-trader";

    public static string ToBrokerAdapter(string adapterKind) =>
        adapterKind switch
        {
            FubonNeo => "fubon-neo",
            PaperTrader => "example",
            _ => throw new ArgumentOutOfRangeException(nameof(adapterKind), adapterKind, "Unknown broker adapter kind."),
        };

    public static string FromBrokerAdapter(string adapter) =>
        string.Equals(adapter, "example", StringComparison.OrdinalIgnoreCase)
            ? PaperTrader
            : FubonNeo;
}

public enum BrokerProfileConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Disabled,
    Error,
}

public sealed class BrokerProfileDocument
{
    public int Version { get; set; } = 1;

    public List<BrokerProfileEntry> Profiles { get; set; } = [];
}

public sealed class BrokerProfileEntry
{
    public required string ProfileId { get; set; }

    public required string DisplayName { get; set; }

    /// <summary>UI adapter kind: <see cref="BrokerAdapterKinds.FubonNeo"/> or <see cref="BrokerAdapterKinds.PaperTrader"/>.</summary>
    public required string AdapterKind { get; set; }

    /// <summary>REQ-011 <c>clientId</c> in brokers.json.</summary>
    public required string ClientId { get; set; }

    public bool Enabled { get; set; } = true;

    /// <summary>Paper-trader optional initial balance display (decimal string).</summary>
    public string? PaperInitialBalance { get; set; }
}

public sealed class BrokerProfileStatusDto
{
    public required string ProfileId { get; set; }

    public required string DisplayName { get; set; }

    public required string AdapterKind { get; set; }

    public required string ClientId { get; set; }

    public bool Enabled { get; set; }

    public required string ConnectionState { get; set; }

    public string? LastError { get; set; }

    public string? PaperInitialBalance { get; set; }
}