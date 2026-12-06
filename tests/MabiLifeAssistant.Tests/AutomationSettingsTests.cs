using System.IO;

namespace MabiLifeAssistant.Tests;

public sealed class AutomationSettingsTests
{
    [Fact]
    public void Normalize_restores_safe_defaults_and_prevents_duplicate_hotkeys()
    {
        var settings = new MabiLifeAssistant.AutomationSettings
        {
            SettingsVersion = 1,
            SelectedSkillIndex = 99,
            StartHotkeyVirtualKey = 0x1B,
            StopHotkeyVirtualKey = 0x21,
            PreviewFramesPerSecond = 0,
        };

        var normalized = MabiLifeAssistant.AutomationSettingsStore.Normalize(settings);

        Assert.Equal(MabiLifeAssistant.AutomationSettingsStore.CurrentVersion, normalized.SettingsVersion);
        Assert.Equal(0, normalized.SelectedSkillIndex);
        Assert.Equal(MabiLifeAssistant.AutomationSettingsStore.DefaultStartHotkey, normalized.StartHotkeyVirtualKey);
        Assert.NotEqual(normalized.StartHotkeyVirtualKey, normalized.StopHotkeyVirtualKey);
        Assert.Equal(10, normalized.PreviewFramesPerSecond);
    }

    [Fact]
    public void Save_and_load_round_trip_user_preferences()
    {
        var path = Path.Combine(Path.GetTempPath(), "MabiLifeAssistantTests", Guid.NewGuid().ToString("N"), "settings.json");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, """
                {
                  "SettingsVersion": 3,
                  "SelectedSkillIndex": 6,
                  "StartHotkeyVirtualKey": 112,
                  "StopHotkeyVirtualKey": 113,
                  "RequireInputStability": false
                }
                """);
            var settings = AutomationSettingsStore.Load(path);
            Assert.False(settings.EnableOcrHardwareAcceleration);
            Assert.True(settings.PreviewEnabled);
            Assert.True(settings.AutoContinueWork);
            Assert.False(settings.AutoCleanBackpack);
            Assert.Equal(10, settings.PreviewFramesPerSecond);
            settings.PreviewEnabled = false;
            settings.PreviewFramesPerSecond = 30;
            settings.EnableOcrHardwareAcceleration = true;
            settings.AutoContinueWork = false;
            settings.AutoCleanBackpack = true;

            Assert.True(MabiLifeAssistant.AutomationSettingsStore.Save(settings, settings.SelectedSkillIndex, path));
            var loaded = MabiLifeAssistant.AutomationSettingsStore.Load(path);

            Assert.Equal(6, loaded.SelectedSkillIndex);
            Assert.Equal(0x70, loaded.StartHotkeyVirtualKey);
            Assert.Equal(0x71, loaded.StopHotkeyVirtualKey);
            Assert.False(loaded.PreviewEnabled);
            Assert.Equal(30, loaded.PreviewFramesPerSecond);
            Assert.True(loaded.EnableOcrHardwareAcceleration);
            Assert.False(loaded.AutoContinueWork);
            Assert.True(loaded.AutoCleanBackpack);
            Assert.DoesNotContain("RequireInputStability", File.ReadAllText(path));
        }
        finally
        {
            var directory = Directory.GetParent(path)?.FullName;
            if (directory is not null && Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
