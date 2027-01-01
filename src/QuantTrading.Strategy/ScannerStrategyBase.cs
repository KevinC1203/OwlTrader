namespace QuantTrading.Strategy;

using QuantTrading.Domain;

public abstract class ScannerStrategyBase
{
    private IScannerStrategyContext? _context;

    public string StrategyId => StrategyBase.ResolveStrategyId(GetType());

    protected bool HasContext => _context is not null;

    protected IScannerStrategyContext Context =>
        _context ?? throw new InvalidOperationException("Scanner strategy has not been started with a context.");

    public virtual IReadOnlyList<ScannerColumnDefinition> DeclareColumns() => [];

    public virtual void OnStart(IScannerStrategyContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    public virtual void OnQuote(InstrumentId symbol, QuoteTick quote)
    {
    }

    public virtual void OnTrade(InstrumentId symbol, TradeTick trade)
    {
    }

    public virtual void OnOrderEvent(OrderEvent orderEvent)
    {
    }

    public virtual void OnTimer(UtcNanoseconds now)
    {
    }

    public virtual void OnStop()
    {
    }

    internal void BindParameters(IReadOnlyDictionary<string, string> parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        StrategyParameterDiscovery.BindParameters(this, parameters);
    }
}
