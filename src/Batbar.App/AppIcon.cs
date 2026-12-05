namespace Batbar.App;

/// <summary>The app icon (Assets/batbar.ico, embedded in the exe).</summary>
internal static class AppIcon
{
    private static Icon Load(Size size)
    {
        try
        {
            using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream("batbar.ico");
            return stream is null ? SystemIcons.Application : new Icon(stream, size);
        }
        catch
        {
            return SystemIcons.Application;
        }
    }

    /// <summary>Notification-area size (16 px at 100%, more at higher scales).</summary>
    public static Icon Small { get; } = Load(SystemInformation.SmallIconSize);
}
