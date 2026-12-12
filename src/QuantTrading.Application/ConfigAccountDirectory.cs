namespace QuantTrading.Application;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class ConfigAccountDirectory : IAccountDirectory
{
    private readonly IAccountBindingCatalog _catalog;

    public ConfigAccountDirectory(IAccountBindingCatalog catalog) =>
        _catalog = catalog;

    public IReadOnlyList<TradingAccountBinding> GetAccounts() => _catalog.List();

    public BrokerCapabilityDeclaration? GetBrokerCapabilities(BrokerClientId clientId) =>
        _catalog.TryGetCapabilities(clientId);
}