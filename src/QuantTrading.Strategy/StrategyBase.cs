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
    private int _entryBarIndex = -1;
    private double _stopLossPoints;
    private double _profitTargetPoints;
    private double _trailingStopPoints;
    private double _peakFavorablePrice;
    private double _troughFavorablePrice;
    private bool _restoredPositionPending;

    public string StrategyId => ResolveStrategyId(GetType());

    public PriceSeries Close => PriceSeries.Close(Data1);

    public PriceSeries Open => PriceSeries.Open(Data1);

    public PriceSeries High => PriceSeries.High(Data1);

    public PriceSeries Low => PriceSeries.Low(Data1);

    public PriceSeries Volume => PriceSeries.Volume(Data1);

    public int BarsSinceEntry
    {
        get
        {
            if (_marketPosition == 0)
            {
                return 0;
            }

            if (_entryBarIndex < 0)
            {
                return Math.Max(1, Data1.CurrentBar - _entryBarIndex);
            }

            return Math.Max(0, Data1.CurrentBar - _entryBarIndex);
        }
    }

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
        TryApplyRestoredEntryTracking();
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
        EvaluateManagedExits();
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

    protected IndicatorSeries SMA(PriceSeries series, int length) =>
        new(barsAgo => StrategyIndicators.SMA(i => (decimal)series[barsAgo + i], length));

    protected double EMA(Func<int, decimal> series, int length) => StrategyIndicators.EMA(series, length);

    protected double EMA(BarSeries series, int length) => EMA(series.Close, length);

    protected IndicatorSeries EMA(PriceSeries series, int length) =>
        new(barsAgo => StrategyIndicators.EMA(i => (decimal)series[barsAgo + i], length));

    protected double ATR(BarSeries data, int length) => StrategyIndicators.ATR(data, length);

    protected double ATR(int length) => StrategyIndicators.ATR(Data1, length);

    protected IndicatorSeries ATRSeries(int length) =>
        new(barsAgo => StrategyIndicators.ATRAt(Data1, length, barsAgo));

    protected double Highest(Func<int, decimal> series, int length) => StrategyIndicators.Highest(series, length);

    protected IndicatorSeries Highest(PriceSeries series, int length) =>
        new(barsAgo => StrategyIndicators.Highest(i => (decimal)series[barsAgo + i], length));

    protected double Lowest(Func<int, decimal> series, int length) => StrategyIndicators.Lowest(series, length);

    protected IndicatorSeries Lowest(PriceSeries series, int length) =>
        new(barsAgo => StrategyIndicators.Lowest(i => (decimal)series[barsAgo + i], length));

    protected double RSI(int period) => StrategyIndicators.RSI(i => (decimal)Close[i], period);

    protected double RSI(PriceSeries series, int period) =>
        StrategyIndicators.RSI(i => (decimal)series[i], period);

    protected IndicatorSeries RSISeries(int period) =>
        new(barsAgo => StrategyIndicators.RSIAt(i => (decimal)Close[barsAgo + i], period, barsAgo));

    protected IndicatorSeries RSISeries(PriceSeries series, int period) =>
        new(barsAgo => StrategyIndicators.RSIAt(i => (decimal)series[barsAgo + i], period, barsAgo));

    protected MacdValue MACD(int fastPeriod = 12, int slowPeriod = 26, int signalPeriod = 9) =>
        StrategyIndicators.MACD(i => (decimal)Close[i], fastPeriod, slowPeriod, signalPeriod);

    protected IndicatorSeries MacdLine(int fastPeriod = 12, int slowPeriod = 26) =>
        new(barsAgo => StrategyIndicators.MACDAt(
            i => (decimal)Close[barsAgo + i],
            fastPeriod,
            slowPeriod,
            1,
            barsAgo).Macd);

    protected IndicatorSeries MacdSignal(int fastPeriod = 12, int slowPeriod = 26, int signalPeriod = 9) =>
        new(barsAgo => StrategyIndicators.MACDAt(
            i => (decimal)Close[barsAgo + i],
            fastPeriod,
            slowPeriod,
            signalPeriod,
            barsAgo).Signal);

    protected IndicatorSeries MacdHist(int fastPeriod = 12, int slowPeriod = 26, int signalPeriod = 9) =>
        new(barsAgo => StrategyIndicators.MACDAt(
            i => (decimal)Close[barsAgo + i],
            fastPeriod,
            slowPeriod,
            signalPeriod,
            barsAgo).Histogram);

    protected BollingerValue BollingerBands(int period = 20, decimal stdDevMultiplier = 2m) =>
        StrategyIndicators.BollingerBands(
            i => (decimal)Close[i],
            period,
            (double)stdDevMultiplier);

    protected IndicatorSeries BollingerUpper(int period = 20, decimal stdDevMultiplier = 2m) =>
        new(barsAgo => StrategyIndicators.BollingerBandsAt(
            i => (decimal)Close[barsAgo + i],
            period,
            (double)stdDevMultiplier,
            barsAgo).Upper);

    protected IndicatorSeries BollingerMiddle(int period = 20, decimal stdDevMultiplier = 2m) =>
        new(barsAgo => StrategyIndicators.BollingerBandsAt(
            i => (decimal)Close[barsAgo + i],
            period,
            (double)stdDevMultiplier,
            barsAgo).Middle);

    protected IndicatorSeries BollingerLower(int period = 20, decimal stdDevMultiplier = 2m) =>
        new(barsAgo => StrategyIndicators.BollingerBandsAt(
            i => (decimal)Close[barsAgo + i],
            period,
            (double)stdDevMultiplier,
            barsAgo).Lower);

    protected StochasticValue Stochastic(int kPeriod = 9, int kSmooth = 3, int dPeriod = 3) =>
        StrategyIndicators.Stochastic(Data1, kPeriod, kSmooth, dPeriod);

    protected IndicatorSeries StochasticK(int kPeriod = 9, int kSmooth = 3, int dPeriod = 3) =>
        new(barsAgo => StrategyIndicators.StochasticAt(Data1, kPeriod, kSmooth, dPeriod, barsAgo).K);

    protected IndicatorSeries StochasticD(int kPeriod = 9, int kSmooth = 3, int dPeriod = 3) =>
        new(barsAgo => StrategyIndicators.StochasticAt(Data1, kPeriod, kSmooth, dPeriod, barsAgo).D);

    protected AdxValue ADX(int period = 14) => StrategyIndicators.ADX(Data1, period);

    protected IndicatorSeries AdxSeries(int period = 14) =>
        new(barsAgo => StrategyIndicators.ADXAt(Data1, period, barsAgo).Adx);

    protected IndicatorSeries PlusDiSeries(int period = 14) =>
        new(barsAgo => StrategyIndicators.ADXAt(Data1, period, barsAgo).PlusDi);

    protected IndicatorSeries MinusDiSeries(int period = 14) =>
        new(barsAgo => StrategyIndicators.ADXAt(Data1, period, barsAgo).MinusDi);

    protected double StdDev(int period) => StrategyIndicators.StdDev(i => (decimal)Close[i], period);

    protected double StdDev(PriceSeries series, int period) =>
        StrategyIndicators.StdDev(i => (decimal)series[i], period);

    protected IndicatorSeries StdDevSeries(int period) =>
        new(barsAgo => StrategyIndicators.StdDevAt(i => (decimal)Close[barsAgo + i], period, barsAgo));

    protected double ROC(int period) => StrategyIndicators.ROC(i => (decimal)Close[i], period);

    protected IndicatorSeries ROCSeries(int period) =>
        new(barsAgo => StrategyIndicators.ROCAt(i => (decimal)Close[barsAgo + i], period, barsAgo));

    protected double VWAP() => StrategyIndicators.VWAP(Data1);

    protected IndicatorSeries VWAPSeries() =>
        new(barsAgo => StrategyIndicators.VWAPAt(Data1, barsAgo));

    protected bool CrossOver(double a, double b, double aPrevious, double bPrevious) =>
        StrategyIndicators.CrossOver(a, aPrevious, b, bPrevious);

    protected bool CrossUnder(double a, double b, double aPrevious, double bPrevious) =>
        StrategyIndicators.CrossUnder(a, aPrevious, b, bPrevious);

    protected bool CrossOver(ISeries<double> a, ISeries<double> b) =>
        StrategyIndicators.CrossOver(a[0], a[1], b[0], b[1]);

    protected bool CrossUnder(ISeries<double> a, ISeries<double> b) =>
        StrategyIndicators.CrossUnder(a[0], a[1], b[0], b[1]);

    protected void ExitAll(string? label = null)
    {
        if (_marketPosition > 0)
        {
            ExitLong(label: label);
        }
        else if (_marketPosition < 0)
        {
            ExitShort(label: label);
        }
    }

    protected void SetStopLoss(double points, string? label = "stop-loss")
    {
        if (points <= 0)
        {
            return;
        }

        _stopLossPoints = points;
        _stopLossLabel = label ?? "stop-loss";
    }

    protected void SetProfitTarget(double points, string? label = "take-profit")
    {
        if (points <= 0)
        {
            return;
        }

        _profitTargetPoints = points;
        _profitTargetLabel = label ?? "take-profit";
    }

    protected void SetTrailingStop(double points, string? label = "trailing-stop")
    {
        if (points <= 0)
        {
            return;
        }

        _trailingStopPoints = points;
        _trailingStopLabel = label ?? "trailing-stop";
    }

    private string _stopLossLabel = "stop-loss";

    private string _profitTargetLabel = "take-profit";

    private string _trailingStopLabel = "trailing-stop";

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

    protected void BuyNextBarAtStop(decimal stopPrice, int qty = 1, string? signalName = null) =>
        EnqueuePendingOrder(StrategyOrderActionKind.Buy, qty, signalName, StrategyOrderExecutionStyle.Stop, stopPrice);

    protected void BuyNextBarAtLimit(decimal limitPrice, int qty = 1, string? signalName = null) =>
        EnqueuePendingOrder(StrategyOrderActionKind.Buy, qty, signalName, StrategyOrderExecutionStyle.Limit, limitPrice);

    protected void SellShortNextBarAtStop(decimal stopPrice, int qty = 1, string? signalName = null) =>
        EnqueuePendingOrder(StrategyOrderActionKind.SellShort, qty, signalName, StrategyOrderExecutionStyle.Stop, stopPrice);

    protected void SellShortNextBarAtLimit(decimal limitPrice, int qty = 1, string? signalName = null) =>
        EnqueuePendingOrder(StrategyOrderActionKind.SellShort, qty, signalName, StrategyOrderExecutionStyle.Limit, limitPrice);

    protected void SellNextBarAtStop(decimal stopPrice, int? qty = null, string? signalName = null)
    {
        if (_marketPosition <= 0)
        {
            return;
        }

        EnqueuePendingOrder(
            StrategyOrderActionKind.ExitLong,
            qty ?? Math.Abs(_currentContracts),
            signalName,
            StrategyOrderExecutionStyle.Stop,
            stopPrice);
    }

    protected void SellNextBarAtLimit(decimal limitPrice, int? qty = null, string? signalName = null)
    {
        if (_marketPosition <= 0)
        {
            return;
        }

        EnqueuePendingOrder(
            StrategyOrderActionKind.ExitLong,
            qty ?? Math.Abs(_currentContracts),
            signalName,
            StrategyOrderExecutionStyle.Limit,
            limitPrice);
    }

    protected void BuyToCoverNextBarAtStop(decimal stopPrice, int? qty = null, string? signalName = null)
    {
        if (_marketPosition >= 0)
        {
            return;
        }

        EnqueuePendingOrder(
            StrategyOrderActionKind.ExitShort,
            qty ?? Math.Abs(_currentContracts),
            signalName,
            StrategyOrderExecutionStyle.Stop,
            stopPrice);
    }

    protected void BuyToCoverNextBarAtLimit(decimal limitPrice, int? qty = null, string? signalName = null)
    {
        if (_marketPosition >= 0)
        {
            return;
        }

        EnqueuePendingOrder(
            StrategyOrderActionKind.ExitShort,
            qty ?? Math.Abs(_currentContracts),
            signalName,
            StrategyOrderExecutionStyle.Limit,
            limitPrice);
    }

    protected virtual void Initialize()
    {
        ResetRiskAndEntryTracking();
    }

    private void ResetRiskAndEntryTracking()
    {
        _entryBarIndex = -1;
        _stopLossPoints = 0;
        _profitTargetPoints = 0;
        _trailingStopPoints = 0;
        _peakFavorablePrice = 0;
        _troughFavorablePrice = 0;
        _restoredPositionPending = false;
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
            OnFlat();
            return;
        }

        if (previous == 0 || Math.Sign(previous) != Math.Sign(_currentContracts))
        {
            _entryPrice = fillPrice;
            OnNewEntry();
            return;
        }

        var total = (Math.Abs(previous) * _entryPrice) + (Math.Abs(signedSignalQuantityDelta) * fillPrice);
        _entryPrice = total / Math.Abs(_currentContracts);
    }

    internal void RestoreSignalPosition(int netQuantity, decimal avgEntryPrice)
    {
        RestorePositionSnapshot(new StrategyPositionSnapshot(
            netQuantity,
            avgEntryPrice,
            EntryTimestampNs: null,
            EntryBarIndex: -1,
            StopLossPoints: 0,
            ProfitTargetPoints: 0,
            TrailingStopPoints: 0,
            PeakFavorablePrice: 0,
            TroughFavorablePrice: 0,
            RestoredPositionPending: netQuantity != 0));
    }

    internal StrategyPositionSnapshot ExportPositionSnapshot()
    {
        return new StrategyPositionSnapshot(
            _currentContracts,
            _entryPrice,
            _entryBarIndex >= 0 && _dataSeries.Length > 0 && Data1.Count > 0
                ? Data1.BarAtIndex(_entryBarIndex).EndTimestamp.Value
                : null,
            _entryBarIndex,
            _stopLossPoints,
            _profitTargetPoints,
            _trailingStopPoints,
            _peakFavorablePrice,
            _troughFavorablePrice,
            _restoredPositionPending);
    }

    internal void RestorePositionSnapshot(StrategyPositionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _currentContracts = snapshot.NetQuantity;
        _marketPosition = snapshot.NetQuantity switch
        {
            > 0 => 1,
            < 0 => -1,
            _ => 0,
        };
        if (snapshot.NetQuantity == 0)
        {
            _entryPrice = 0m;
            OnFlat();
            return;
        }

        _entryPrice = snapshot.AvgEntryPrice;
        _entryBarIndex = snapshot.EntryBarIndex;
        _stopLossPoints = snapshot.StopLossPoints;
        _profitTargetPoints = snapshot.ProfitTargetPoints;
        _trailingStopPoints = snapshot.TrailingStopPoints;
        _peakFavorablePrice = snapshot.PeakFavorablePrice;
        _troughFavorablePrice = snapshot.TroughFavorablePrice;
        _restoredPositionPending = snapshot.RestoredPositionPending;
        TryApplyRestoredEntryTracking();
    }

    internal void ApplyVirtualFill(StrategyOrderActionKind kind, int quantity, decimal fillPrice)
    {
        var previousPosition = _marketPosition;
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

        if (_marketPosition == 0)
        {
            OnFlat();
        }
        else if (previousPosition == 0 || previousPosition != _marketPosition)
        {
            OnNewEntry();
        }
    }

    public static string ResolveStrategyId(Type strategyType)
    {
        var attr = strategyType.GetCustomAttributes(typeof(StrategyAttribute), inherit: false)
            .OfType<StrategyAttribute>()
            .FirstOrDefault();
        if (attr is not null)
        {
            return attr.Id;
        }

        return InferStrategyIdFromTypeName(strategyType.Name);
    }

    public static string ResolveStrategyDisplayName(Type strategyType)
    {
        var attr = strategyType.GetCustomAttributes(typeof(StrategyAttribute), inherit: false)
            .OfType<StrategyAttribute>()
            .FirstOrDefault();
        return attr?.DisplayName ?? strategyType.Name;
    }

    internal static string InferStrategyIdFromTypeName(string typeName)
    {
        var name = typeName;
        if (name.EndsWith("Strategy", StringComparison.Ordinal))
        {
            name = name[..^"Strategy".Length];
        }

        if (name.Length == 0)
        {
            return typeName.ToLowerInvariant();
        }

        var chars = new List<char>(name.Length + 8);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c) && i > 0
                && (char.IsLower(name[i - 1])
                    || (i + 1 < name.Length && char.IsLower(name[i + 1]))))
            {
                chars.Add('-');
            }

            chars.Add(char.ToLowerInvariant(c));
        }

        return new string(chars.ToArray());
    }

    private void OnNewEntry()
    {
        if (_dataSeries.Length == 0 || Data1.Count == 0)
        {
            _entryBarIndex = 0;
            return;
        }

        _entryBarIndex = Data1.CurrentBar;
        _peakFavorablePrice = (double)Data1.High(0);
        _troughFavorablePrice = (double)Data1.Low(0);
    }

    private void OnFlat()
    {
        _entryBarIndex = -1;
        _stopLossPoints = 0;
        _profitTargetPoints = 0;
        _trailingStopPoints = 0;
        _peakFavorablePrice = 0;
        _troughFavorablePrice = 0;
        _restoredPositionPending = false;
    }

    private void TryApplyRestoredEntryTracking()
    {
        if (!_restoredPositionPending || _marketPosition == 0 || _dataSeries.Length == 0 || Data1.Count == 0)
        {
            return;
        }

        _entryBarIndex = Data1.CurrentBar - 1;
        _peakFavorablePrice = (double)Data1.High(0);
        _troughFavorablePrice = (double)Data1.Low(0);
        _restoredPositionPending = false;
    }

    private void EvaluateManagedExits()
    {
        if (_marketPosition == 0 || BarsSinceEntry == 0)
        {
            return;
        }

        if (Data1.Count == 0)
        {
            return;
        }

        var high = (double)Data1.High(0);
        var low = (double)Data1.Low(0);
        var entry = (double)_entryPrice;

        if (_marketPosition > 0)
        {
            _peakFavorablePrice = Math.Max(_peakFavorablePrice, high);

            if (_stopLossPoints > 0)
            {
                var stop = (decimal)(entry - _stopLossPoints);
                if (low <= (double)stop)
                {
                    EmitManagedIntrabarExit(StrategyOrderActionKind.ExitLong, stop, _stopLossLabel, StrategyOrderExecutionStyle.Stop);
                    return;
                }
            }

            if (_profitTargetPoints > 0)
            {
                var target = (decimal)(entry + _profitTargetPoints);
                if (high >= (double)target)
                {
                    EmitManagedIntrabarExit(StrategyOrderActionKind.ExitLong, target, _profitTargetLabel, StrategyOrderExecutionStyle.Limit);
                    return;
                }
            }

            if (_trailingStopPoints > 0)
            {
                var trailStop = (decimal)(_peakFavorablePrice - _trailingStopPoints);
                if (low <= (double)trailStop)
                {
                    EmitManagedIntrabarExit(StrategyOrderActionKind.ExitLong, trailStop, _trailingStopLabel, StrategyOrderExecutionStyle.Stop);
                }
            }
        }
        else if (_marketPosition < 0)
        {
            _troughFavorablePrice = Math.Min(_troughFavorablePrice, low);

            if (_stopLossPoints > 0)
            {
                var stop = (decimal)(entry + _stopLossPoints);
                if (high >= (double)stop)
                {
                    EmitManagedIntrabarExit(StrategyOrderActionKind.ExitShort, stop, _stopLossLabel, StrategyOrderExecutionStyle.Stop);
                    return;
                }
            }

            if (_profitTargetPoints > 0)
            {
                var target = (decimal)(entry - _profitTargetPoints);
                if (low <= (double)target)
                {
                    EmitManagedIntrabarExit(StrategyOrderActionKind.ExitShort, target, _profitTargetLabel, StrategyOrderExecutionStyle.Limit);
                    return;
                }
            }

            if (_trailingStopPoints > 0)
            {
                var trailStop = (decimal)(_troughFavorablePrice + _trailingStopPoints);
                if (high >= (double)trailStop)
                {
                    EmitManagedIntrabarExit(StrategyOrderActionKind.ExitShort, trailStop, _trailingStopLabel, StrategyOrderExecutionStyle.Stop);
                }
            }
        }
    }

    private void EmitManagedIntrabarExit(
        StrategyOrderActionKind kind,
        decimal triggerPrice,
        string label,
        StrategyOrderExecutionStyle style)
    {
        _pendingIntents.Clear();
        var qty = Math.Abs(_currentContracts);
        EnqueueIntent(kind, qty, label, style, triggerPrice, activatesNextBar: false);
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

    private void EnqueuePendingOrder(
        StrategyOrderActionKind kind,
        int quantity,
        string? label,
        StrategyOrderExecutionStyle style,
        decimal triggerPrice)
    {
        EnqueueIntent(kind, quantity, label, style, triggerPrice, activatesNextBar: true);
    }

    private void EnqueueIntent(
        StrategyOrderActionKind kind,
        int quantity,
        string? label,
        StrategyOrderExecutionStyle style = StrategyOrderExecutionStyle.MarketAtBarClose,
        decimal? triggerPrice = null,
        bool activatesNextBar = false)
    {
        if (quantity <= 0)
        {
            return;
        }

        var closeTime = Data1.Count > 0 ? Data1.Time(0) : DateTimeOffset.UtcNow;
        var ns = closeTime.ToUnixTimeMilliseconds() * 1_000_000L;
        _pendingIntents.Add(new StrategyOrderIntent(
            kind,
            quantity,
            label,
            new UtcNanoseconds(ns),
            style,
            triggerPrice,
            activatesNextBar));
    }

}

public sealed record ValidationResult(bool IsValid, string? ErrorMessage)
{
    public static ValidationResult Ok() => new(true, null);

    public static ValidationResult Fail(string message) => new(false, message);
}