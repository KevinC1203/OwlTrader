namespace QuantTrading.Execution;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public static class AccountAssetRoutingValidator
{
    public static bool TryValidate(
        OrderRequest request,
        IAccountBindingCatalog? catalog,
        out string? reason)
    {
        reason = null;
        if (request.AccountId is not { } accountId || catalog is null)
        {
            return true;
        }

        if (!catalog.TryResolve(accountId, out var binding))
        {
            reason = $"Unknown account '{accountId.Value}'.";
            return false;
        }

        var assetClass = InstrumentAssetClassifier.Classify(request.InstrumentId);
        if (assetClass == AssetClass.Unknown)
        {
            reason = $"Unsupported instrument '{request.InstrumentId.Value}'.";
            return false;
        }

        if (!binding.AllowsAssetClass(assetClass))
        {
            reason = $"Account '{accountId.Value}' does not allow {assetClass} orders.";
            return false;
        }

        return true;
    }
}