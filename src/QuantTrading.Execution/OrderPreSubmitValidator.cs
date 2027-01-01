namespace QuantTrading.Execution;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

/// <summary>REQ-002 §2 local checks before broker submission.</summary>
public static class OrderPreSubmitValidator
{
    public static bool TryValidate(
        OrderRequest request,
        out string rejectionCode,
        out string reason,
        IInstrumentSpecificationSource? instrumentSpecifications = null,
        TradingSessionKind sessionKind = TradingSessionKind.Day,
        bool requireVerifiedProducts = false)
    {
        ArgumentNullException.ThrowIfNull(request);

        try
        {
            OrderRequestValidation.ValidateShape(request);
        }
        catch (ArgumentException ex)
        {
            rejectionCode = "SHAPE";
            reason = ex.Message;
            return false;
        }

        if (request.OrderType == OrderType.Market && request.TimeInForce == TimeInForce.Day)
        {
            rejectionCode = "REQ002_MARKET_ROD";
            reason = "Market orders cannot use ROD/Day time in force.";
            return false;
        }

        if (request.ClientOrderId.Value.Length > 10)
        {
            rejectionCode = "REQ002_USERDEF_LENGTH";
            reason = "ClientOrderId exceeds 10 characters.";
            return false;
        }

        if (!request.ClientOrderId.Value.All(char.IsAsciiLetterOrDigit))
        {
            rejectionCode = "REQ002_USERDEF_CHARSET";
            reason = "ClientOrderId must be alphanumeric ASCII.";
            return false;
        }

        CalendarSpreadSymbol? spread = null;
        if (request.IsSpreadOrder)
        {
            if (request.TimeInForce is not (TimeInForce.Day or TimeInForce.ImmediateOrCancel))
            {
                rejectionCode = "REQ014_SPREAD_TIF";
                reason = "Calendar spread orders only support Day (ROD) or ImmediateOrCancel (IOC) time in force.";
                return false;
            }

            if (!CalendarSpreadSymbol.TryValidateLegOrder(
                    request.InstrumentId,
                    request.SecondLeg!.InstrumentId,
                    out spread,
                    out var legError))
            {
                rejectionCode = "REQ014_SPREAD_LEG_ORDER";
                reason = legError;
                return false;
            }
        }

        var specInstrumentId = spread?.NearLeg ?? request.InstrumentId;
        var assetClass = InstrumentAssetClassifier.Classify(specInstrumentId);
        if (instrumentSpecifications is not null
            && assetClass is AssetClass.Future or AssetClass.Option)
        {
            var specRequest = request;
            if (request.IsSpreadOrder)
            {
                var normalizedLimit = request.LimitPrice is { } lp && lp.Value < 0m
                    ? new Price(Math.Abs(lp.Value))
                    : request.LimitPrice;
                specRequest = request with
                {
                    InstrumentId = specInstrumentId,
                    LimitPrice = normalizedLimit,
                };
            }

            var spec = instrumentSpecifications.ValidateOrder(specRequest, sessionKind, requireVerifiedProducts);
            if (!spec.IsValid)
            {
                rejectionCode = spec.Code;
                reason = spec.Reason;
                return false;
            }
        }

        rejectionCode = string.Empty;
        reason = string.Empty;
        return true;
    }
}