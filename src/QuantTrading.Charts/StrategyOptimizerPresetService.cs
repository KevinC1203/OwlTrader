namespace QuantTrading.Charts;

using System.Text.Json;
using System.Text.Json.Serialization;
using QuantTrading.Charts.Settings;

public sealed class StrategyOptimizerPresetService
{
    public const string DocumentName = "chart.strategy-optimizer-presets";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly DesktopSettingsService _settings;

    public StrategyOptimizerPresetService(DesktopSettingsService settings) => _settings = settings;

    public OptimizerPresetStore Load()
    {
        try
        {
            var json = _settings.ReadDocument(DocumentName);
            return JsonSerializer.Deserialize<OptimizerPresetStore>(json, JsonOptions) ?? new OptimizerPresetStore();
        }
        catch (FileNotFoundException)
        {
            return new OptimizerPresetStore();
        }
    }

    public OptimizerPresetStore Save(OptimizerPresetStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        var normalized = new OptimizerPresetStore
        {
            Presets = store.Presets
                .GroupBy(p => p.PresetName, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.Last())
                .OrderBy(p => p.PresetName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
        };
        _settings.WriteDocument(DocumentName, JsonSerializer.Serialize(normalized, JsonOptions));
        return normalized;
    }

    public OptimizerPresetStore Upsert(OptimizerParameterPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentException.ThrowIfNullOrWhiteSpace(preset.PresetName);
        var store = Load();
        store.Presets.RemoveAll(p => string.Equals(p.PresetName, preset.PresetName, StringComparison.OrdinalIgnoreCase));
        store.Presets.Add(preset);
        return Save(store);
    }

    public OptimizerPresetStore Delete(string presetName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presetName);
        var store = Load();
        store.Presets.RemoveAll(p => string.Equals(p.PresetName, presetName, StringComparison.OrdinalIgnoreCase));
        return Save(store);
    }
}

public sealed class OptimizerPresetStore
{
    public List<OptimizerParameterPreset> Presets { get; set; } = [];
}

public sealed class OptimizerParameterPreset
{
    public string PresetName { get; set; } = string.Empty;

    public string StrategyName { get; set; } = string.Empty;

    public List<OptimizerPresetParamRange> Ranges { get; set; } = [];
}

public sealed class OptimizerPresetParamRange
{
    public string ParamName { get; set; } = string.Empty;

    public bool Enabled { get; set; }

    public decimal Min { get; set; }

    public decimal Max { get; set; }

    public decimal Step { get; set; }
}