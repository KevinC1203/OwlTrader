using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

/// <summary>REQ-000 product rules for pre-submit and adapter symbol lookup.</summary>
public interface IInstrumentSpecificationSource
{
    InstrumentSpecificationValidation ValidateOrder(
        OrderRequest request,
        TradingSessionKind sessionKind,
        bool requireVerifiedProducts);

    string? TryGetBrokerOrderSymbol(InstrumentId instrumentId);
}

public readonly record struct InstrumentSpecificationValidation(bool IsValid, string Code, string Reason)
{
    public static InstrumentSpecificationValidation Accept() => new(true, string.Empty, string.Empty);

    public static InstrumentSpecificationValidation Reject(string code, string reason) => new(false, code, reason);
}