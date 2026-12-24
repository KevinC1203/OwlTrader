namespace QuantTrading.Strategy.Live;

using QuantTrading.Domain;

public sealed class LiveBarSeriesStore
{
    private readonly List<Bar> _closedBars = [];
    private Bar? _forming;

    public int ClosedCount => _closedBars.Count;

    public void SeedHistory(IReadOnlyList<Bar> historicalBars)
    {
        _closedBars.Clear();
        _forming = null;
        foreach (var bar in historicalBars.OrderBy(b => b.StartTimestamp.Value))
        {
            _closedBars.Add(bar with { IsClosed = true });
        }
    }

    public bool TryApplyTickBar(Bar bar, out int currentIndex, out bool barClosed)
    {
        barClosed = false;
        currentIndex = -1;
        if (bar.IsClosed)
        {
            if (_forming is not null && _forming.StartTimestamp.Value == bar.StartTimestamp.Value)
            {
                _closedBars.Add(bar with { IsClosed = true });
            }
            else
            {
                _closedBars.Add(bar with { IsClosed = true });
            }

            _forming = null;
            barClosed = true;
            currentIndex = _closedBars.Count - 1;
            return true;
        }

        if (_forming is not null && _forming.StartTimestamp.Value == bar.StartTimestamp.Value)
        {
            _forming = bar;
        }
        else
        {
            _forming = bar;
        }

        currentIndex = _closedBars.Count;
        return true;
    }

    public IReadOnlyList<Bar> SnapshotForStrategy()
    {
        if (_forming is null)
        {
            return _closedBars;
        }

        var copy = new List<Bar>(_closedBars.Count + 1);
        copy.AddRange(_closedBars);
        copy.Add(_forming);
        return copy;
    }
}