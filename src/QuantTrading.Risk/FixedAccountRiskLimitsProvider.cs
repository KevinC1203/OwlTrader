namespace QuantTrading.Risk;

using QuantTrading.Domain;

public sealed class FixedAccountRiskLimitsProvider : IAccountRiskLimitsProvider
{
    private readonly RiskLimits _limits;

    public FixedAccountRiskLimitsProvider(RiskLimits limits) =>
        _limits = limits;

    public RiskLimits GetLimits(AccountId accountId) => _limits;
}