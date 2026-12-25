namespace QuantTrading.Execution;

using QuantTrading.Domain;

/// <summary>REQ-013 shape checks for Taiwan equities and options (board lots).</summary>
public static class EquityOrderShapeValidator
{
    public const decimal StockBoardLotShares = 1000m;

    public static bool TryValidate(OrderRequest request, out string code, out string reason)
    {
        ArgumentNullException.ThrowIfNull(request);
        var asset = InstrumentAssetClassifier.Classify(request.InstrumentId);
        if (asset == AssetClass.Stock)
        {
            var qty = request.Quantity.Value;
            if (qty < 1 || qty != decimal.Truncate(qty))
            {
                code = "STOCK_QTY";
                reason = "Stock quantity must be a positive whole number of shares.";
                return false;
            }

            if (qty >= StockBoardLotShares && qty % StockBoardLotShares != 0)
            {
                code = "STOCK_BOARD_LOT";
                reason = $"Stock quantity {qty} must be a multiple of {StockBoardLotShares} board-lot shares, or below {StockBoardLotShares} for odd-lot.";
                return false;
            }
        }
        else if (asset == AssetClass.Option)
        {
            var qty = request.Quantity.Value;
            if (qty < 1 || qty != decimal.Truncate(qty))
            {
                code = "OPTION_QTY";
                reason = "Option quantity must be a positive whole number of contracts.";
                return false;
            }
        }

        code = string.Empty;
        reason = string.Empty;
        return true;
    }
}