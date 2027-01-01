namespace QuantTrading.BrokerRouting;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

/// <summary>Thread-safe reloadable <see cref="IAccountBindingCatalog"/> for post-login account discovery.</summary>
public sealed class AccountBindingCatalogHolder : IAccountBindingCatalog
{
    private volatile IAccountBindingCatalog _current;

    public AccountBindingCatalogHolder(
        IEnumerable<TradingAccountBinding> accounts,
        IEnumerable<BrokerCapabilityDeclaration> capabilities)
    {
        _current = new AccountBindingCatalog(accounts, capabilities);
    }

    public void ReloadFromDisk(string brokersJsonPath, string accountsJsonPath)
    {
        var loaded = BrokerConfigDocuments.LoadRequired(brokersJsonPath, accountsJsonPath);
        _current = new AccountBindingCatalog(loaded.Accounts, loaded.Brokers);
    }

    public IReadOnlyList<TradingAccountBinding> List() => _current.List();

    public bool TryResolve(AccountId accountId, out TradingAccountBinding binding) =>
        _current.TryResolve(accountId, out binding);

    public BrokerCapabilityDeclaration? TryGetCapabilities(BrokerClientId clientId) =>
        _current.TryGetCapabilities(clientId);

    public void UpsertBindings(IEnumerable<TradingAccountBinding> bindings) =>
        _current.UpsertBindings(bindings);
}