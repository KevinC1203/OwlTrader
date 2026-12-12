namespace QuantTrading.Risk;

using QuantTrading.Domain;

public interface IAccountRiskLimitsProvider
{
    RiskLimits GetLimits(AccountId accountId);
}