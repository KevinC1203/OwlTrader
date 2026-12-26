namespace QuantTrading.Charts.Settings;

public enum SymbolSearchSourceMode
{
    All,
    Broker,
    Local,
}

public static class SymbolSearchSourceModeParser
{
    public static SymbolSearchSourceMode Parse(string? raw) =>
        (raw ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "broker" => SymbolSearchSourceMode.Broker,
            "local" => SymbolSearchSourceMode.Local,
            _ => SymbolSearchSourceMode.All,
        };
}