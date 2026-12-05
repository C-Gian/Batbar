namespace Batbar.Taskbar;

/// <summary>
/// Puts one of our windows inside the Windows taskbar and keeps it there.
/// All sizes are physical pixels.
/// </summary>
public interface ITaskbarHost : IDisposable
{
    /// <summary>True while our window is embedded and the taskbar is alive.</summary>
    bool IsAttached { get; }

    /// <summary>Taskbar scale factor (1.0 = 100%, 1.25 = 125%, ...).</summary>
    float Scale { get; }

    /// <summary>Height available to our window.</summary>
    int Height { get; }

    /// <summary>Embeds <paramref name="window"/> into the taskbar. Returns false if not possible.</summary>
    bool Attach(IntPtr window, int width);

    /// <summary>Changes the width reserved for our window (e.g. when devices are added/removed).</summary>
    void SetWidth(int width);

    /// <summary>
    /// Call about once per second: re-applies our space if Explorer re-laid out the taskbar.
    /// Returns false if the embedding was lost (e.g. Explorer restarted) and Attach must be called again.
    /// </summary>
    bool Maintain();

    /// <summary>
    /// Color of the taskbar where our window sits, as 0x00BBGGRR (Win32 COLORREF), or null.
    /// Call after <see cref="Attach"/> and before showing the window.
    /// </summary>
    int? SampleBackground();

    /// <summary>Gives the space back to the taskbar and releases our window.</summary>
    void Detach();
}
