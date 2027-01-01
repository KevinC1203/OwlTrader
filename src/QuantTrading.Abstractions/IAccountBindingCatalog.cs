using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

public interface IAccountBindingCatalog
{
    IReadOnlyList<TradingAccountBinding> List();

    bool TryResolve(AccountId accountId, out TradingAccountBinding binding);

    BrokerCapabilityDeclaration? TryGetCapabilities(BrokerClientId clientId);

    void UpsertBindings(IEnumerable<TradingAccountBinding> bindings);
}