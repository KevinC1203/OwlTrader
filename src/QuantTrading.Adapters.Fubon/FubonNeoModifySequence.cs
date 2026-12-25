namespace QuantTrading.Adapters.Fubon;

/// <summary>Orders Fubon amend API calls so a failed price change never masks a quantity attempt.</summary>
public static class FubonNeoModifySequence
{
    public static bool TryRunPriceThenQuantity<TResponse>(
        bool wantsPrice,
        Func<TResponse> modifyPrice,
        bool wantsQuantity,
        Func<TResponse> modifyQuantity,
        Func<TResponse, bool> isSuccess,
        out TResponse? lastResponse,
        out string? failureMessage)
        where TResponse : class
    {
        lastResponse = null;
        failureMessage = null;
        if (wantsPrice)
        {
            var priceResponse = modifyPrice();
            lastResponse = priceResponse;
            if (!isSuccess(priceResponse))
            {
                failureMessage = "Price modification failed.";
                return false;
            }
        }

        if (wantsQuantity)
        {
            var qtyResponse = modifyQuantity();
            lastResponse = qtyResponse;
            if (!isSuccess(qtyResponse))
            {
                failureMessage = "Quantity modification failed.";
                return false;
            }
        }

        if (lastResponse is null)
        {
            failureMessage = "No modification fields were applied.";
            return false;
        }

        return true;
    }
}