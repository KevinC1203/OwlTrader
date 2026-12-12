namespace QuantTrading.Portfolio;

using QuantTrading.Abstractions;
using QuantTrading.Cache;
using QuantTrading.Domain;

public sealed class PortfolioView : IPortfolioView
{
    private readonly TradingCache _cache;

    public PortfolioView(TradingCache cache) => _cache = cache;

    public AccountSnapshot? GetAccount(AccountId accountId) => _cache.GetAccount(accountId);

    public Position? GetPosition(AccountId accountId, InstrumentId instrumentId) =>
        _cache.GetPosition(accountId, instrumentId);

    public IReadOnlyList<Position> GetPositions(AccountId accountId) => _cache.GetPositions(accountId);

    public decimal GetRealizedPnL(AccountId accountId) =>
        _cache.GetPositions(accountId).Sum(p => p.RealizedPnL.Value);

    public decimal GetUnrealizedPnL(AccountId accountId) =>
        _cache.GetPositions(accountId).Sum(p => p.UnrealizedPnL.Value);

    public decimal GetEquity(AccountId accountId)
    {
        var account = _cache.GetAccount(accountId);
        return account?.Equity.Value
            ?? GetRealizedPnL(accountId) + GetUnrealizedPnL(accountId);
    }
}