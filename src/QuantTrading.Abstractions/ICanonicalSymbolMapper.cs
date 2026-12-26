namespace QuantTrading.Abstractions;

using QuantTrading.Domain;

public interface ICanonicalSymbolMapper
{
    bool TryResolveCanonical(string sourceId, string externalCode, out string canonicalSymbol);

    bool TryResolveExternal(string canonicalSymbol, string sourceId, out string externalCode);

    string? TryResolveExecutionSymbol(string canonicalSymbol, string adapterId);

    SymbolSourceMapping GetEffectiveMapping(string canonicalSymbol);

    IReadOnlyList<string> FindCanonicalSymbolsMatchingQuery(string query);
}