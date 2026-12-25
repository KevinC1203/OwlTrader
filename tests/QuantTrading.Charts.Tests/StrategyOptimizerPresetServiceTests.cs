namespace QuantTrading.Charts.Tests;

using QuantTrading.Charts;
using QuantTrading.Charts.Settings;

public sealed class StrategyOptimizerPresetServiceTests
{
    [Fact]
    public void REQ_OptimizerPresets_AC01_SaveLoadOverwriteDelete()
    {
        var repoRoot = FindRepoRoot();
        var root = Path.Combine(Path.GetTempPath(), "owl-preset-" + Guid.NewGuid().ToString("N"));
        var layout = new DesktopConfigLayout(root, repoRoot);
        var settings = new DesktopSettingsService(layout);
        var svc = new StrategyOptimizerPresetService(settings);

        var preset = new OptimizerParameterPreset
        {
            PresetName = "ema-test",
            StrategyName = "ema-cross",
            Ranges =
            [
                new OptimizerPresetParamRange
                {
                    ParamName = "Fast",
                    Enabled = true,
                    Min = 3,
                    Max = 9,
                    Step = 1,
                },
            ],
        };

        svc.Upsert(preset);
        var loaded = svc.Load();
        Assert.Single(loaded.Presets);
        Assert.Equal("ema-test", loaded.Presets[0].PresetName);

        preset.Ranges[0].Max = 12;
        svc.Upsert(preset);
        loaded = svc.Load();
        Assert.Single(loaded.Presets);
        Assert.Equal(12m, loaded.Presets[0].Ranges[0].Max);

        svc.Delete("ema-test");
        loaded = svc.Load();
        Assert.Empty(loaded.Presets);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "QuantTrading.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root.");
    }
}