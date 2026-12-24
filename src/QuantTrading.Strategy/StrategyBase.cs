namespace QuantTrading.Strategy;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public abstract class StrategyBase : IStrategy
{
    private readonly List<StrategyOrderIntent> _pendingIntents = [];
    private IReadOnlyDictionary<string, string> _parameters = new Dictionary<string, string>();
    private BarSeries[] _dataSeries = [];
    private bool _initialized;
    private int _marketPosition;
    private int _currentContracts;
    private decimal _entryPrice;

    public string StrategyId => ResolveStrategyId(GetType());

    public BarSeries Data1 => Data(1);

    public BarSeries Data2 => Data(2);

    public BarSeries Data3 => Data(3);

    public virtual int MaxBarsBack { get; set; } = 50;

    /// <summary>When true, strategy logic runs on intra-bar <c>BarUpdated</c> ticks as well as bar close.</summary>
    public virtual bool EvaluateOnTick => false;

    public int MarketPosition => _marketPosition;

    public int CurrentContracts => _currentContracts;

    public decimal EntryPrice => _entryPrice;

    internal IReadOnlyList<StrategyOrderIntent> DrainOrderIntents()
    {
        var copy = _pendingIntents.ToList();
        _pendingIntents.Clear();
        return copy;
    }

    internal void ConfigureBarSeries(IReadOnlyList<IReadOnlyList<Bar>> series)
    {
        _dataSeries = series.Select(static bars => new BarSeries(bars)).ToArray();
    }

    internal void BindParameters(IReadOnlyDictionary<string, string> parameters)
    {
        _parameters = parameters;
        StrategyParameterDiscovery.BindParameters(this, parameters);
    }

    internal void RunBarClose(int data1Index) => RunBarEvaluation(data1Index, requireClosedBar: true);

    internal void RunBarIntraBar(int data1Index) => RunBarEvaluation(data1Index, requireClosedBar: false);

    private void RunBarEvaluation(int data1Index, bool requireClosedBar)
    {
        if (_dataSeries.Length == 0)
        {
            return;
        }

        _dataSeries[0].SetCurrentIndex(data1Index);
        var primaryEnd = _dataSeries[0].BarAtIndex(data1Index).EndTimestamp;
        for (var i = 1; i < _dataSeries.Length; i++)
        {
            var aligned = _dataSeries[i].FindLatestIndexAtOrBefore(primaryEnd);
            if (aligned < 0)
            {
                return;
            }

            _dataSeries[i].SetCurrentIndex(aligned);
        }

        if (!IsWarmupSatisfied())
        {
            return;
        }

        if (!_initialized)
        {
            Initialize();
            _initialized = true;
        }

        _ = requireClosedBar;
        OnBarUpdate();
    }

    public BarSeries Data(int oneBasedIndex)
    {
        if (oneBasedIndex < 1 || oneBasedIndex > _dataSeries.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(oneBasedIndex));
        }

        return _dataSeries[oneBasedIndex - 1];
    }

    protected double SMA(Func<int, decimal> series, int length) => StrategyIndicators.SMA(series, length);

    protected double SMA(BarSeries series, int length) => SMA(series.Close, length);

    protected double EMA(Func<int, decimal> series, int length) => StrategyIndicators.EMA(series, length);

    protected double EMA(BarSeries series, int length) => EMA(series.Close, length);

    protected double ATR(BarSeries data, int length) => StrategyIndicators.ATR(data, length);

    protected double Highest(Func<int, decimal> series, int length) => StrategyIndicators.Highest(series, length);

    protected double Lowest(Func<int, decimal> series, int length) => StrategyIndicators.Lowest(series, length);

    protected bool CrossOver(double a, double b, double aPrevious, double bPrevious) =>
        StrategyIndicators.CrossOver(a, aPrevious, b, bPrevious);

    protected bool CrossUnder(double a, double b, double aPrevious, double bPrevious) =>
        StrategyIndicators.CrossUnder(a, aPrevious, b, bPrevious);

    protected void Buy(int quantity = 1, string? label = null) =>
        EnqueueIntent(StrategyOrderActionKind.Buy, quantity, label);

    protected void SellShort(int quantity = 1, string? label = null) =>
        EnqueueIntent(StrategyOrderActionKind.SellShort, quantity, label);

    protected void ExitLong(int? quantity = null, string? label = null)
    {
        if (_marketPosition <= 0)
        {
            return;
        }

        var qty = quantity ?? Math.Abs(_currentContracts);
        EnqueueIntent(StrategyOrderActionKind.ExitLong, qty, label);
    }

    protected void ExitShort(int? quantity = null, string? label = null)
    {
        if (_marketPosition >= 0)
        {
            return;
        }

        var qty = quantity ?? Math.Abs(_currentContracts);
        EnqueueIntent(StrategyOrderActionKind.ExitShort, qty, label);
    }

    protected virtual void Initialize()
    {
    }

    protected abstract void OnBarUpdate();

    public virtual void OnStart(IStrategyContext context)
    {
        BindParameters(_parameters);
        Initialize();
        _initialized = true;
    }

    public virtual void OnQuote(QuoteTick quote)
    {
    }

    public virtual void OnTrade(TradeTick trade)
    {
    }

    public virtual void OnBar(Bar bar)
    {
    }

    public virtual void OnOrderEvent(OrderEvent orderEvent)
    {
    }

    public virtual void OnStop()
    {
    }

    internal void ApplySignalFill(int signedSignalQuantityDelta, decimal fillPrice)
    {
        if (signedSignalQuantityDelta == 0)
        {
            return;
        }

        var previous = _currentContracts;
        _currentContracts += signedSignalQuantityDelta;
        _marketPosition = _currentContracts switch
        {
            > 0 => 1,
            < 0 => -1,
            _ => 0,
        };

        if (_currentContracts == 0)
        {
            _entryPrice = 0m;
            return;
        }

        if (previous == 0 || Math.Sign(previous) != Math.Sign(_currentContracts))
        {
            _entryPrice = fillPrice;
            return;
        }

        var total = (Math.Abs(previous) * _entryPrice) + (Math.Abs(signedSignalQuantityDelta) * fillPrice);
        _entryPrice = total / Math.Abs(_currentContracts);
    }

    internal void RestoreSignalPosition(int netQuantity, decimal avgEntryPrice)
    {
        _currentContracts = netQuantity;
        _marketPosition = netQuantity switch
        {
            > 0 => 1,
            < 0 => -1,
            _ => 0,
        };
        _entryPrice = netQuantity == 0 ? 0m : avgEntryPrice;
    }

    internal void ApplyVirtualFill(StrategyOrderActionKind kind, int quantity, decimal fillPrice)
    {
        switch (kind)
        {
            case StrategyOrderActionKind.Buy:
                if (_marketPosition < 0)
                {
                    _currentContracts = quantity;
                    _marketPosition = 1;
                }
                else
                {
                    _currentContracts += quantity;
                    _marketPosition = _currentContracts > 0 ? 1 : _marketPosition;
                }

                _entryPrice = fillPrice;
                break;
            case StrategyOrderActionKind.SellShort:
                if (_marketPosition > 0)
                {
                    _currentContracts = -quantity;
                    _marketPosition = -1;
                }
                else
                {
                    _currentContracts -= quantity;
                    _marketPosition = _currentContracts < 0 ? -1 : _marketPosition;
                }

                _entryPrice = fillPrice;
                break;
            case StrategyOrderActionKind.ExitLong:
                _currentContracts = Math.Max(0, _currentContracts - quantity);
                _marketPosition = _currentContracts > 0 ? 1 : 0;
                if (_marketPosition == 0)
                {
                    _entryPrice = 0;
                }

                break;
            case StrategyOrderActionKind.ExitShort:
                _currentContracts = Math.Min(0, _currentContracts + quantity);
                _marketPosition = _currentContracts < 0 ? -1 : 0;
                if (_marketPosition == 0)
                {
                    _entryPrice = 0;
                }

                break;
        }
    }

    public static string ResolveStrategyId(Type strategyType)
    {
        var attr = strategyType.GetCustomAttributes(typeof(StrategyAttribute), inherit: false)
            .OfType<StrategyAttribute>()
            .FirstOrDefault();
        return attr?.Id ?? strategyType.Name;
    }

    public static ValidationResult ValidateMaxBarsBack(int maxBarsBack, int loadedBarCount)
    {
        if (maxBarsBack <= 0)
        {
            return ValidationResult.Fail("MaxBarsBack must be greater than zero.");
        }

        if (maxBarsBack > loadedBarCount)
        {
            return ValidationResult.Fail(
                $"MaxBarsBack ({maxBarsBack}) cannot exceed loaded bar count ({loadedBarCount}).");
        }

        return ValidationResult.Ok();
    }

    private bool IsWarmupSatisfied()
    {
        if (Data1.Count < MaxBarsBack)
        {
            return false;
        }

        for (var i = 1; i < _dataSeries.Length; i++)
        {
            if (_dataSeries[i].Count < MaxBarsBack)
            {
                return false;
            }
        }

        return true;
    }

    private void EnqueueIntent(StrategyOrderActionKind kind, int quantity, string? label)
    {
        if (quantity <= 0)
        {
            return;
        }

        var closeTime = Data1.Count > 0 ? Data1.Time(0) : DateTimeOffset.UtcNow;
        var ns = closeTime.ToUnixTimeMilliseconds() * 1_000_000L;
        _pendingIntents.Add(new StrategyOrderIntent(kind, quantity, label, new UtcNanoseconds(ns)));
    }

}

public sealed record ValidationResult(bool IsValid, string? ErrorMessage)
{
    public static ValidationResult Ok() => new(true, null);

    public static ValidationResult Fail(string message) => new(false, message);
}