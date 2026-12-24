namespace QuantTrading.Strategy;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class StrategyAttribute : Attribute
{
    public StrategyAttribute(string id, string displayName, string description = "")
    {
        Id = id;
        DisplayName = displayName;
        Description = description;
    }

    public string Id { get; }

    public string DisplayName { get; }

    public string Description { get; }
}

[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class ParameterAttribute : Attribute
{
    public ParameterAttribute(string name, string? displayName = null, double defaultValue = 0)
    {
        Name = name;
        DisplayName = displayName;
        Default = defaultValue;
    }

    public string Name { get; }

    public string? DisplayName { get; }

    public double Default { get; set; }

    public double Min { get; set; } = double.NaN;

    public double Max { get; set; } = double.NaN;

    public double Step { get; set; } = double.NaN;
}