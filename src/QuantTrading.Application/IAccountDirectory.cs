using QuantTrading.Domain;

namespace QuantTrading.Application;

public interface IAccountDirectory
{
    IReadOnlyList<TradingAccountBinding> GetAccounts();

    BrokerCapabilityDeclaration? GetBrokerCapabilities(BrokerClientId clientId);
}