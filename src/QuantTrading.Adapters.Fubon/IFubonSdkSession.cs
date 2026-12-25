namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;

/// <summary>Testable facade over <see cref="FubonSDK"/> trading endpoints.</summary>
public interface IFubonSdkSession
{
    Account Account { get; }

    FutOptFunctions FutOpt { get; }

    StockFunctions Stock { get; }
}