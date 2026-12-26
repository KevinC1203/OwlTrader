namespace QuantTrading.Charts.Settings;

using QuantTrading.Abstractions;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class CanonicalSymbolMapper : ICanonicalSymbolMapper
{
    private readonly Func<string, SymbolDefinition?> _tryGetSymbol;
    private readonly Func<string, SymbolSourceMapping?> _tryGetStoredMapping;
    private readonly Dictionary<string, string> _externalToCanonical;
    private readonly Dictionary<string, Dictionary<string, string>> _canonicalToExternal;

    public CanonicalSymbolMapper(
        Func<string, SymbolDefinition?> tryGetSymbol,
        Func<string, SymbolSourceMapping?> tryGetStoredMapping,
        IEnumerable<(string Canonical, SymbolSourceMapping Mapping)> effectiveMappings)
    {
        _tryGetSymbol = tryGetSymbol;
        _tryGetStoredMapping = tryGetStoredMapping;
        _externalToCanonical = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        _canonicalToExternal = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var (canonical, mapping) in effectiveMappings)
        {
            IndexMapping(canonical, mapping);
        }
    }

    public bool TryResolveCanonical(string sourceId, string externalCode, out string canonicalSymbol)
    {
        var key = BuildExternalKey(sourceId, externalCode);
        return _externalToCanonical.TryGetValue(key, out canonicalSymbol!);
    }

    public bool TryResolveExternal(string canonicalSymbol, string sourceId, out string externalCode)
    {
        externalCode = string.Empty;
        if (!_canonicalToExternal.TryGetValue(canonicalSymbol.Trim(), out var map))
        {
            return false;
        }

        return map.TryGetValue(NormalizeSourceId(sourceId), out externalCode!);
    }

    public string? TryResolveExecutionSymbol(string canonicalSymbol, string adapterId)
    {
        var mapping = GetEffectiveMapping(canonicalSymbol);
        var match = mapping.ExecutionMappings.FirstOrDefault(
            m => string.Equals(m.AdapterId, adapterId, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            return match.SymbolCode;
        }

        return null;
    }

    public SymbolSourceMapping GetEffectiveMapping(string canonicalSymbol)
    {
        var key = canonicalSymbol.Trim();
        if (_tryGetStoredMapping(key) is { } stored)
        {
            return stored;
        }

        return TaiwanFuturesSourceMappingDefaults.ResolveForSymbol(key, _tryGetSymbol(key));
    }

    public IReadOnlyList<string> FindCanonicalSymbolsMatchingQuery(string query)
    {
        var q = query.Trim();
        if (q.Length == 0)
        {
            return [];
        }

        var hits = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var canonical in _canonicalToExternal.Keys)
        {
            var def = _tryGetSymbol(canonical);
            if (SymbolSearchMatcher.Matches(q, canonical, def?.DisplayName))
            {
                hits.Add(canonical);
            }

            var mapping = GetEffectiveMapping(canonical);
            foreach (var external in mapping.ExternalCodes)
            {
                if (SymbolSearchMatcher.Matches(q, external.Code, null, external.SourceId))
                {
                    hits.Add(canonical);
                }
            }
        }

        return hits.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void IndexMapping(string canonical, SymbolSourceMapping mapping)
    {
        if (!_canonicalToExternal.TryGetValue(canonical, out var map))
        {
            map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _canonicalToExternal[canonical] = map;
        }

        map[canonical] = canonical;
        _externalToCanonical[BuildExternalKey("canonical", canonical)] = canonical;

        foreach (var external in mapping.ExternalCodes)
        {
            var source = NormalizeSourceId(external.SourceId);
            map[source] = external.Code;
            var externalKey = BuildExternalKey(source, external.Code);
            if (!_externalToCanonical.TryGetValue(externalKey, out var existing)
                || PreferCanonical(canonical, existing))
            {
                _externalToCanonical[externalKey] = canonical;
            }
        }
    }

    private static string BuildExternalKey(string sourceId, string code) =>
        $"{NormalizeSourceId(sourceId)}:{code.Trim().ToUpperInvariant()}";

    private static string NormalizeSourceId(string sourceId) =>
        sourceId.Trim().ToLowerInvariant();

    private static bool PreferCanonical(string candidate, string incumbent)
    {
        if (string.Equals(candidate, incumbent, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var candidateIsCont = candidate.EndsWith("_CONT", StringComparison.OrdinalIgnoreCase);
        var incumbentIsCont = incumbent.EndsWith("_CONT", StringComparison.OrdinalIgnoreCase);
        if (candidateIsCont != incumbentIsCont)
        {
            return !candidateIsCont;
        }

        return candidate.Length < incumbent.Length;
    }
}