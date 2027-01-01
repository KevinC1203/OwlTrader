namespace QuantTrading.BrokerRouting;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class AccountBindingCatalog : IAccountBindingCatalog
{
    private readonly object _gate = new();
    private Dictionary<AccountId, TradingAccountBinding> _byAccount;
    private readonly IReadOnlyDictionary<BrokerClientId, BrokerCapabilityDeclaration> _capabilities;

    public AccountBindingCatalog(
        IEnumerable<TradingAccountBinding> accounts,
        IEnumerable<BrokerCapabilityDeclaration> capabilities)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(capabilities);
        var accountList = accounts.ToList();

        _byAccount = accountList.ToDictionary(a => a.AccountId);
        _capabilities = capabilities.ToDictionary(c => c.ClientId);
    }

    public IReadOnlyList<TradingAccountBinding> List()
    {
        lock (_gate)
        {
            return _byAccount.Values.ToList();
        }
    }

    public bool TryResolve(AccountId accountId, out TradingAccountBinding binding)
    {
        lock (_gate)
        {
            return _byAccount.TryGetValue(accountId, out binding!);
        }
    }

    public BrokerCapabilityDeclaration? TryGetCapabilities(BrokerClientId clientId) =>
        _capabilities.TryGetValue(clientId, out var cap) ? cap : null;

    public void ReplaceBindingsForClient(BrokerClientId clientId, IEnumerable<TradingAccountBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        lock (_gate)
        {
            var next = new Dictionary<AccountId, TradingAccountBinding>(_byAccount);
            // Remove all existing bindings for this client
            var toRemove = next.Values.Where(b => b.ExecutionClientId == clientId || b.DataClientId == clientId).Select(b => b.AccountId).ToList();
            foreach (var r in toRemove)
            {
                next.Remove(r);
            }

            foreach (var b in bindings)
            {
                next[b.AccountId] = b;
            }

            _byAccount = next;
        }
    }

    public void UpsertBindings(IEnumerable<TradingAccountBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        lock (_gate)
        {
            var next = new Dictionary<AccountId, TradingAccountBinding>(_byAccount);
            foreach (var b in bindings)
            {
                next[b.AccountId] = b;
            }

            _byAccount = next;
        }
    }
}