namespace QuantTrading.BrokerRouting;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class AccountBindingCatalog : IAccountBindingCatalog
{
    private readonly IReadOnlyDictionary<AccountId, TradingAccountBinding> _byAccount;
    private readonly IReadOnlyDictionary<BrokerClientId, BrokerCapabilityDeclaration> _capabilities;

    public AccountBindingCatalog(
        IEnumerable<TradingAccountBinding> accounts,
        IEnumerable<BrokerCapabilityDeclaration> capabilities)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(capabilities);
        var accountList = accounts.ToList();
        if (accountList.Count == 0)
        {
            throw new InvalidOperationException("At least one trading account binding is required.");
        }

        _byAccount = accountList.ToDictionary(a => a.AccountId);
        _capabilities = capabilities.ToDictionary(c => c.ClientId);
    }

    public IReadOnlyList<TradingAccountBinding> List() => _byAccount.Values.ToList();

    public bool TryResolve(AccountId accountId, out TradingAccountBinding binding) =>
        _byAccount.TryGetValue(accountId, out binding!);

    public BrokerCapabilityDeclaration? TryGetCapabilities(BrokerClientId clientId) =>
        _capabilities.TryGetValue(clientId, out var cap) ? cap : null;
}