using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

public interface IPortfolioView
{
    AccountSnapshot? GetAccount(AccountId accountId);

    Position? GetPosition(AccountId accountId, InstrumentId instrumentId);

    IReadOnlyList<Position> GetPositions(AccountId accountId);

    decimal GetRealizedPnL(AccountId accountId);

    decimal GetUnrealizedPnL(AccountId accountId);

    decimal GetEquity(AccountId accountId);
}