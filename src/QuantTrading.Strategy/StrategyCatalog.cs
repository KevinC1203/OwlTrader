namespace QuantTrading.Strategy;

using System.Collections.Concurrent;
using QuantTrading.Strategy.BuiltIn;
using QuantTrading.Strategy.Roslyn;

public sealed record StrategyCatalogEntry(
    string Id,
    string DisplayName,
    string Description,
    bool IsScript,
    string? SourceFile,
    IReadOnlyList<StrategyParameterDescriptor> Parameters);

public sealed class StrategyCatalog
{
    private readonly RoslynStrategyLoader? _roslyn;
    private readonly ConcurrentDictionary<string, LoadedStrategyType> _roslynTypes = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<StrategyCatalogEntry> _cache = [];

    public StrategyCatalog(RoslynStrategyLoader? roslyn = null) => _roslyn = roslyn;

    public IReadOnlyList<StrategyCatalogEntry> Refresh()
    {
        var entries = new List<StrategyCatalogEntry>
        {
            Describe(typeof(SmaCrossStrategy), isScript: false, sourceFile: null),
        };

        if (_roslyn is not null)
        {
            _roslynTypes.Clear();
            foreach (var loaded in _roslyn.LoadAllFromDirectory())
            {
                _roslynTypes[loaded.StrategyId] = loaded;
                if (entries.Any(e => string.Equals(e.Id, loaded.StrategyId, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                entries.Add(new StrategyCatalogEntry(
                    loaded.StrategyId,
                    loaded.DisplayName,
                    loaded.Description,
                    true,
                    loaded.SourceFile,
                    StrategyParameterDiscovery.DiscoverParameters(loaded.ClrType)));
            }
        }

        _cache = entries;
        return _cache;
    }

    public IReadOnlyList<StrategyCatalogEntry> Entries => _cache.Count == 0 ? Refresh() : _cache;

    public StrategyBase? Create(string strategyId, IReadOnlyDictionary<string, string> parameters)
    {
        if (string.Equals(strategyId, StrategyBase.ResolveStrategyId(typeof(SmaCrossStrategy)), StringComparison.OrdinalIgnoreCase))
        {
            var builtIn = new SmaCrossStrategy();
            builtIn.BindParameters(parameters);
            return builtIn;
        }

        if (_roslynTypes.Count == 0 && _roslyn is not null)
        {
            Refresh();
        }

        if (!_roslynTypes.TryGetValue(strategyId, out var loaded) || _roslyn is null)
        {
            return null;
        }

        var instance = _roslyn.CreateInstance(loaded);
        if (instance is null)
        {
            return null;
        }

        instance.BindParameters(parameters);
        return instance;
    }

    private static StrategyCatalogEntry Describe(Type type, bool isScript, string? sourceFile)
    {
        var attr = type.GetCustomAttributes(typeof(StrategyAttribute), false).OfType<StrategyAttribute>().FirstOrDefault();
        var id = StrategyBase.ResolveStrategyId(type);
        return new StrategyCatalogEntry(
            id,
            StrategyBase.ResolveStrategyDisplayName(type),
            attr?.Description ?? string.Empty,
            isScript,
            sourceFile,
            StrategyParameterDiscovery.DiscoverParameters(type));
    }
}