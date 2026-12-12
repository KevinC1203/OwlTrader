namespace QuantTrading.Risk;

using QuantTrading.Domain;

public static class AccountRiskLimitsCatalog
{
    public static IAccountRiskLimitsProvider LoadRequired(
        string defaultRiskLimitsPath,
        IReadOnlyList<TradingAccountBinding> accounts,
        string accountsConfigDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultRiskLimitsPath);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountsConfigDirectory);

        var defaultLimits = RiskLimitsFile.LoadRequired(defaultRiskLimitsPath).ToRiskLimits();
        var overrides = new Dictionary<AccountId, RiskLimits>();
        foreach (var account in accounts)
        {
            if (string.IsNullOrWhiteSpace(account.RiskLimitsRef))
            {
                continue;
            }

            var refPath = account.RiskLimitsRef;
            var resolved = Path.IsPathRooted(refPath)
                ? refPath
                : Path.GetFullPath(Path.Combine(accountsConfigDirectory, refPath));
            overrides[account.AccountId] = RiskLimitsFile.LoadRequired(resolved).ToRiskLimits();
        }

        return overrides.Count == 0
            ? new FixedAccountRiskLimitsProvider(defaultLimits)
            : new ConfiguredAccountRiskLimitsProvider(defaultLimits, overrides);
    }
}