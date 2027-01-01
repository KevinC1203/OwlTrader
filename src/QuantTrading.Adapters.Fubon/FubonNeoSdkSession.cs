namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class FubonNeoSdkSession : IFubonSdkSession
{
    private readonly FubonNeoSession _session;
    private readonly IAccountBindingCatalog _catalog;

    public FubonNeoSdkSession(FubonNeoSession session, IAccountBindingCatalog catalog)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
    }

    public Account ResolveAccount(AccountId accountId) => _session.ResolveSdkAccount(accountId, _catalog);

    public FutOptFunctions FutOpt => _session.Sdk.FutOpt;

    public StockFunctions Stock => _session.Sdk.Stock;
}