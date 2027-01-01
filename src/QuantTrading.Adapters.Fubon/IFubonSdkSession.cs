namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Domain;

/// <summary>Testable facade over <see cref="FubonSDK"/> trading endpoints.</summary>
public interface IFubonSdkSession
{
    Account ResolveAccount(AccountId accountId);

    FutOptFunctions FutOpt { get; }

    StockFunctions Stock { get; }
}