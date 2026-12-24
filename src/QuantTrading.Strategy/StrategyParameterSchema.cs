namespace QuantTrading.Strategy;

using System.Globalization;
using System.Reflection;

public enum StrategyParameterKind
{
    Double,
    Int32,
    Decimal,
    Boolean,
    String,
}

public sealed record StrategyParameterDescriptor(
    string Name,
    string DisplayName,
    StrategyParameterKind Kind,
    string DefaultValue,
    double? Min,
    double? Max,
    double? Step);

public static class StrategyParameterDiscovery
{
    public static IReadOnlyList<StrategyParameterDescriptor> DiscoverParameters(Type strategyType)
    {
        var list = new List<StrategyParameterDescriptor>();
        foreach (var prop in strategyType.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            var attr = prop.GetCustomAttribute<ParameterAttribute>();
            if (attr is null)
            {
                continue;
            }

            var kind = Classify(prop.PropertyType);
            if (kind is null)
            {
                continue;
            }

            var displayName = string.IsNullOrWhiteSpace(attr.DisplayName) ? attr.Name : attr.DisplayName;
            list.Add(new StrategyParameterDescriptor(
                attr.Name,
                displayName,
                kind.Value,
                FormatDefault(kind.Value, attr.Default),
                double.IsNaN(attr.Min) ? null : attr.Min,
                double.IsNaN(attr.Max) ? null : attr.Max,
                double.IsNaN(attr.Step) ? null : attr.Step));
        }

        return list;
    }

    public static void BindParameters(object strategy, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(strategy);
        foreach (var prop in strategy.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            var attr = prop.GetCustomAttribute<ParameterAttribute>();
            if (attr is null || !prop.CanWrite)
            {
                continue;
            }

            var key = attr.Name;
            if (!values.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw))
            {
                raw = FormatDefault(Classify(prop.PropertyType) ?? StrategyParameterKind.Double, attr.Default);
            }

            var converted = ConvertTo(prop.PropertyType, raw);
            prop.SetValue(strategy, converted);
        }
    }

    private static StrategyParameterKind? Classify(Type type)
    {
        if (type == typeof(double))
        {
            return StrategyParameterKind.Double;
        }

        if (type == typeof(int))
        {
            return StrategyParameterKind.Int32;
        }

        if (type == typeof(decimal))
        {
            return StrategyParameterKind.Decimal;
        }

        if (type == typeof(bool))
        {
            return StrategyParameterKind.Boolean;
        }

        if (type == typeof(string))
        {
            return StrategyParameterKind.String;
        }

        return null;
    }

    private static string FormatDefault(StrategyParameterKind kind, double defaultDouble) =>
        kind switch
        {
            StrategyParameterKind.Boolean => defaultDouble != 0 ? "true" : "false",
            StrategyParameterKind.Int32 => ((int)defaultDouble).ToString(CultureInfo.InvariantCulture),
            StrategyParameterKind.Decimal => defaultDouble.ToString(CultureInfo.InvariantCulture),
            StrategyParameterKind.String => string.Empty,
            _ => defaultDouble.ToString(CultureInfo.InvariantCulture),
        };

    private static object? ConvertTo(Type type, string raw)
    {
        if (type == typeof(string))
        {
            return raw;
        }

        if (type == typeof(bool))
        {
            return bool.TryParse(raw, out var b) ? b : raw is "1" or "yes";
        }

        if (type == typeof(int))
        {
            return int.Parse(raw, CultureInfo.InvariantCulture);
        }

        if (type == typeof(decimal))
        {
            return decimal.Parse(raw, CultureInfo.InvariantCulture);
        }

        if (type == typeof(double))
        {
            return double.Parse(raw, CultureInfo.InvariantCulture);
        }

        throw new NotSupportedException($"Parameter type '{type.Name}' is not supported.");
    }
}