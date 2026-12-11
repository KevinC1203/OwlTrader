namespace QuantTrading.Backtest;

public sealed class BacktestEventLog
{
    private readonly List<string> _entries = new();
    private readonly object _gate = new();

    public IReadOnlyList<string> Entries
    {
        get
        {
            lock (_gate)
            {
                return _entries.ToList();
            }
        }
    }

    public void Add(string entry)
    {
        lock (_gate)
        {
            _entries.Add(entry);
        }
    }

    public string Serialize()
    {
        lock (_gate)
        {
            return string.Join('\n', _entries);
        }
    }
}