namespace QuantTrading.Charts.Settings;

using System.Collections.Concurrent;

public sealed class MemoryDesktopSecretStore : IDesktopSecretStore
{
    private readonly ConcurrentDictionary<string, string> _values = new(StringComparer.Ordinal);

    public void Set(string connectionRef, string field, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionRef);
        ArgumentException.ThrowIfNullOrWhiteSpace(field);
        ArgumentNullException.ThrowIfNull(value);
        _values[Key(connectionRef, field)] = value;
    }

    public string? Get(string connectionRef, string field) =>
        _values.TryGetValue(Key(connectionRef, field), out var value) ? value : null;

    public bool Has(string connectionRef, string field) =>
        _values.ContainsKey(Key(connectionRef, field));

    public void Delete(string connectionRef, string field) =>
        _values.TryRemove(Key(connectionRef, field), out _);

    internal static string Key(string connectionRef, string field) =>
        $"OwlTrader/Fubon/{connectionRef}/{field}";
}
