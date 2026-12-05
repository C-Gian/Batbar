using Batbar.Core.Diagnostics;
using Microsoft.Win32;

namespace Batbar.App.Settings;

/// <summary>
/// "Start with Windows": a value in HKCU\...\Run pointing to batbar.exe.
/// HKCU = current user only, so no administrator rights are needed.
/// </summary>
internal static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "batbar";

    private static string ExePath => Environment.ProcessPath ?? Application.ExecutablePath;

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) is string value &&
                       value.Trim('"').Equals(ExePath, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }
    }

    public static void Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(ValueName, $"\"{ExePath}\"");
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
            Log.Info($"Start with Windows: {(enabled ? "on" : "off")} ({ExePath})");
        }
        catch (Exception ex)
        {
            Log.Error("Start with Windows: cannot change the registry", ex);
        }
    }
}
