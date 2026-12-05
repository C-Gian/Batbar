using Batbar.Core.Diagnostics;

namespace Batbar.Taskbar;

public static class TaskbarHostFactory
{
    /// <summary>Windows 11 starts at build 22000.</summary>
    public static bool IsWindows11 => Environment.OSVersion.Version.Build >= 22000;

    /// <summary>Returns the host for this Windows version, or null if not supported yet.</summary>
    public static ITaskbarHost? Create()
    {
        if (IsWindows11)
        {
            Log.Warn("Taskbar: Windows 11 embedding is not implemented yet (roadmap phase 4)");
            return null;
        }
        return new Win10TaskbarHost();
    }
}
