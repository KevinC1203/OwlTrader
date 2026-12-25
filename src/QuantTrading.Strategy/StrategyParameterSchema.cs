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
            if (!TryReadParameterAttribute(prop, out var name, out var displayName, out var defaultDouble, out var min, out var max, out var step))
            {
                continue;
            }

            var kind = Classify(prop.PropertyType);
            if (kind is null)
            {
                continue;
            }

            list.Add(new StrategyParameterDescriptor(
                name,
                string.IsNullOrWhiteSpace(displayName) ? name : displayName,
                kind.Value,
                FormatDefault(kind.Value, defaultDouble),
                min,
                max,
                step));
        }

        return list;
    }

    public static void BindParameters(object strategy, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(strategy);
        foreach (var prop in strategy.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (!TryReadParameterAttribute(prop, out var name, out _, out var defaultDouble, out _, out _, out _))
            {
                continue;
            }

            if (!prop.CanWrite)
            {
                continue;
            }

            if (!TryGetParameterValue(values, name, out var raw) || string.IsNullOrWhiteSpace(raw))
            {
                raw = FormatDefault(Classify(prop.PropertyType) ?? StrategyParameterKind.Double, defaultDouble);
            }

            var converted = ConvertTo(prop.PropertyType, raw);
            prop.SetValue(strategy, converted);
        }
    }

    public static bool TryGetParameterValue(IReadOnlyDictionary<string, string> values, string name, out string raw)
    {
        if (values.TryGetValue(name, out raw!))
        {
            return true;
        }

        foreach (var pair in values)
        {
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                raw = pair.Value;
                return true;
            }
        }

        raw = string.Empty;
        return false;
    }

    private static bool TryReadParameterAttribute(
        PropertyInfo prop,
        out string name,
        out string? displayName,
        out double defaultDouble,
        out double? min,
        out double? max,
        out double? step)
    {
        name = string.Empty;
        displayName = null;
        defaultDouble = 0;
        min = null;
        max = null;
        step = null;

        var attr = prop.GetCustomAttribute<ParameterAttribute>();
        if (attr is not null)
        {
            name = attr.Name;
            displayName = attr.DisplayName;
            defaultDouble = attr.Default;
            min = double.IsNaN(attr.Min) ? null : attr.Min;
            max = double.IsNaN(attr.Max) ? null : attr.Max;
            step = double.IsNaN(attr.Step) ? null : attr.Step;
            return true;
        }

        var paramAttr = prop.GetCustomAttribute<ParamAttribute>();
        if (paramAttr is not null)
        {
            name = prop.Name;
            displayName = string.IsNullOrWhiteSpace(paramAttr.DisplayName) ? name : paramAttr.DisplayName;
            defaultDouble = ReadPropertyDefaultAsDouble(prop, prop.DeclaringType!);
            return true;
        }

        foreach (var data in prop.GetCustomAttributesData())
        {
            var attrName = data.AttributeType.Name;
            if (!string.Equals(attrName, nameof(ParameterAttribute), StringComparison.Ordinal)
                && !string.Equals(attrName, nameof(ParamAttribute), StringComparison.Ordinal))
            {
                continue;
            }

            var isParam = string.Equals(attrName, nameof(ParamAttribute), StringComparison.Ordinal);

            var args = data.ConstructorArguments;
            if (isParam)
            {
                name = prop.Name;
                if (args.Count > 0 && args[0].Value is string displayCtor)
                {
                    displayName = displayCtor;
                }
            }
            else
            {
                name = args.Count > 0 ? args[0].Value?.ToString() ?? prop.Name : prop.Name;
                displayName = args.Count > 1 ? args[1].Value?.ToString() : null;
                defaultDouble = args.Count > 2 && args[2].Value is double dv ? dv : 0;
            }

            foreach (var named in data.NamedArguments)
            {
                if (isParam)
                {
                    if (named.MemberName == "DisplayName")
                    {
                        displayName = named.TypedValue.Value?.ToString();
                    }

                    continue;
                }

                switch (named.MemberName)
                {
                    case "DisplayName":
                        displayName = named.TypedValue.Value?.ToString();
                        break;
                    case "Default":
                        if (named.TypedValue.Value is double d)
                        {
                            defaultDouble = d;
                        }

                        break;
                    case "Min":
                        if (named.TypedValue.Value is double mn)
                        {
                            min = mn;
                        }

                        break;
                    case "Max":
                        if (named.TypedValue.Value is double mx)
                        {
                            max = mx;
                        }

                        break;
                    case "Step":
                        if (named.TypedValue.Value is double st)
                        {
                            step = st;
                        }

                        break;
                }
            }

            if (isParam)
            {
                displayName = string.IsNullOrWhiteSpace(displayName) ? prop.Name : displayName;
                defaultDouble = ReadPropertyDefaultAsDouble(prop, prop.DeclaringType!);
            }

            return true;
        }

        return false;
    }

    private static double ReadPropertyDefaultAsDouble(PropertyInfo prop, Type declaringType)
    {
        try
        {
            if (declaringType.IsAbstract)
            {
                return 0;
            }

            var instance = Activator.CreateInstance(declaringType);
            if (instance is null)
            {
                return 0;
            }

            var value = prop.GetValue(instance);
            return value switch
            {
                int i => i,
                double d => d,
                decimal m => (double)m,
                bool b => b ? 1 : 0,
                _ => 0,
            };
        }
        catch
        {
            return 0;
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