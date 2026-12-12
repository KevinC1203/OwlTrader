namespace QuantTrading.BrokerRouting;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

/// <summary>REQ-011 AC-02: refuse live when margin check enabled but broker lacks query.</summary>
public static class BrokerLiveStartupValidator
{
    public static void ValidateMarginQuerySupport(
        IAccountBindingCatalog catalog,
        bool marginCheckEnabled)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (!marginCheckEnabled)
        {
            return;
        }

        foreach (var binding in catalog.List())
        {
            var capabilities = catalog.TryGetCapabilities(binding.ExecutionClientId);
            if (capabilities is { SupportsMarginQuery: false })
            {
                throw new InvalidOperationException(
                    $"Account '{binding.AccountId}' uses client '{binding.ExecutionClientId}' with supportsMarginQuery=false while margin check is enabled.");
            }
        }
    }
}