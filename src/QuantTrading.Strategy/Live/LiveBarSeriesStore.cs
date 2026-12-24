namespace QuantTrading.Strategy.Live;

using QuantTrading.Domain;

public sealed class LiveBarSeriesStore
{
    private readonly List<Bar> _closedBars = [];
    private Bar? _forming;

    public int ClosedCount => _closedBars.Count;

    public int TotalBarCount => _closedBars.Count + (_forming is null ? 0 : 1);

    public void SeedHistory(IReadOnlyList<Bar> historicalBars)
    {
        _closedBars.Clear();
        _forming = null;
        foreach (var bar in historicalBars.OrderBy(b => b.StartTimestamp.Value))
        {
            UpsertClosed(bar with { IsClosed = true });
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
                _forming = null;
                UpsertClosed(bar with { IsClosed = true });
            }
            else
            {
                UpsertClosed(bar with { IsClosed = true });
            }

            barClosed = true;
            currentIndex = _closedBars.Count - 1;
            return true;
        }

        if (_forming is not null && _forming.StartTimestamp.Value == bar.StartTimestamp.Value)
        {
            _forming = bar;
        }
        else if (_closedBars.Count > 0 && _closedBars[^1].StartTimestamp.Value == bar.StartTimestamp.Value)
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

    private void UpsertClosed(Bar bar)
    {
        if (_closedBars.Count > 0 && _closedBars[^1].StartTimestamp.Value == bar.StartTimestamp.Value)
        {
            _closedBars[^1] = bar;
            return;
        }

        _closedBars.Add(bar);
    }
}