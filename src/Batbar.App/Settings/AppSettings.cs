using System.Text.Json;
using Batbar.Core.Diagnostics;
using Batbar.Core.Models;

namespace Batbar.App.Settings;

/// <summary>
/// User settings, saved as JSON in %AppData%\batbar\settings.json.
/// A missing or broken file never stops the app: defaults are used instead.
/// </summary>
internal sealed class AppSettings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "batbar", "settings.json");

    /// <summary>Seconds between full refreshes.</summary>
    public int RefreshSeconds { get; set; } = 60;

    /// <summary>Show devices that are off, dimmed, instead of hiding them.</summary>
    public bool ShowDisconnected { get; set; }

    /// <summary>Show just the device rings in the taskbar.</summary>
    public bool MinimalWidget { get; set; }

    public bool LowBatteryAlert { get; set; } = true;

    public int LowBatteryThreshold { get; set; } = 15;

    /// <summary>Look for a new version on GitHub at startup and twice a day, and notify.</summary>
    public bool AutoUpdateCheck { get; set; } = true;

    /// <summary>"system", "en" or "it".</summary>
    public string Language { get; set; } = "system";

    /// <summary>Device id → custom name.</summary>
    public Dictionary<string, string> CustomNames { get; set; } = new();

    /// <summary>Device id → icon chosen by the user.</summary>
    public Dictionary<string, DeviceKind> CustomKinds { get; set; } = new();

    /// <summary>Device id → name at the time it was hidden (to list it in the menu).</summary>
    public Dictionary<string, string> Hidden { get; set; } = new();

    public static readonly int[] RefreshChoices = { 30, 60, 120, 300 };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json);
                if (settings is not null) return settings.Sanitized();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Settings: cannot read settings.json, using defaults", ex);
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
            File.Move(temp, FilePath, overwrite: true); // write-then-rename: never leaves a half-written file
        }
        catch (Exception ex)
        {
            Log.Error("Settings: cannot save settings.json", ex);
        }
    }

    private AppSettings Sanitized()
    {
        RefreshSeconds = Math.Clamp(RefreshSeconds, 10, 3600);
        LowBatteryThreshold = Math.Clamp(LowBatteryThreshold, 5, 50);
        CustomNames ??= new();
        CustomKinds ??= new();
        Hidden ??= new();
        Language = Language is "en" or "it" ? Language : "system";
        return this;
    }

    /// <summary>Applies custom names/icons and hides what the user hid.</summary>
    public IReadOnlyList<DeviceBattery> Apply(IReadOnlyList<DeviceBattery> devices) =>
        devices
            .Where(d => !Hidden.ContainsKey(d.Id))
            .Where(d => d.Connected || ShowDisconnected)
            .Select(d => d with
            {
                Name = CustomNames.TryGetValue(d.Id, out var name) ? name : d.Name,
                Kind = CustomKinds.TryGetValue(d.Id, out var kind) ? kind : d.Kind,
            })
            .ToList();
}
