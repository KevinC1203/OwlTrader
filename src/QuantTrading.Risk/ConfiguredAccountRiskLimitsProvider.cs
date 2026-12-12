namespace QuantTrading.Risk;

using QuantTrading.Domain;

public sealed class ConfiguredAccountRiskLimitsProvider : IAccountRiskLimitsProvider
{
    private readonly RiskLimits _default;
    private readonly IReadOnlyDictionary<AccountId, RiskLimits> _overrides;

    public ConfiguredAccountRiskLimitsProvider(
        RiskLimits defaultLimits,
        IReadOnlyDictionary<AccountId, RiskLimits> overrides)
    {
        _default = defaultLimits;
        _overrides = overrides;
    }

    public RiskLimits GetLimits(AccountId accountId) =>
        _overrides.TryGetValue(accountId, out var limits) ? limits : _default;
}