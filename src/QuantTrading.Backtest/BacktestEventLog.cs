namespace QuantTrading.Backtest;

public sealed class BacktestEventLog
{
    private readonly List<string> _entries = new();

    public IReadOnlyList<string> Entries => _entries;

    public void Add(string entry) => _entries.Add(entry);

    public string Serialize() => string.Join('\n', _entries);
}