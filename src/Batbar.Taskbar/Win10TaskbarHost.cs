using Batbar.Core.Diagnostics;
using static Batbar.Taskbar.NativeMethods;

namespace Batbar.Taskbar;

/// <summary>
/// Windows 10 taskbar embedding (same technique as TrafficMonitor).
/// </summary>
/// <remarks>
/// The Windows 10 taskbar is a tree of classic Win32 windows:
/// <code>
/// Shell_TrayWnd                 the whole taskbar
///  ├─ ReBarWindow32             the middle strip, between Start/Search and the clock area
///  │   └─ MSTaskSwWClass        the buttons of open programs
///  └─ TrayNotifyWnd             icons + clock
/// </code>
/// We make our window a child of ReBarWindow32, shrink MSTaskSwWClass by our width and place our
/// window in the freed space at the right end, next to the clock area.
/// Explorer sometimes re-lays out the taskbar and gives the space back to the program buttons:
/// <see cref="Maintain"/> (called every second) takes it again.
/// Only horizontal taskbars (bottom/top) are supported.
/// </remarks>
public sealed class Win10TaskbarHost : ITaskbarHost
{
    private IntPtr _tray;
    private IntPtr _rebar;
    private IntPtr _taskSwitch;
    private IntPtr _window;
    private int _width;

    public bool IsAttached => _window != IntPtr.Zero && IsWindow(_window) && IsWindow(_tray) && IsWindow(_taskSwitch);

    public float Scale => _tray == IntPtr.Zero ? 1f : Math.Max(1, GetDpiForWindow(_tray)) / 96f;

    public int Height => GetClientRect(_rebar, out var r) ? r.Height : 0;

    public bool Attach(IntPtr window, int width)
    {
        _tray = FindWindow("Shell_TrayWnd", null);
        _rebar = _tray == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(_tray, IntPtr.Zero, "ReBarWindow32", null);
        _taskSwitch = _rebar == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(_rebar, IntPtr.Zero, "MSTaskSwWClass", null);

        if (_tray == IntPtr.Zero || _rebar == IntPtr.Zero || _taskSwitch == IntPtr.Zero)
        {
            Log.Warn($"Taskbar: windows not found (tray={_tray}, rebar={_rebar}, taskSwitch={_taskSwitch})");
            return false;
        }

        if (!GetWindowRect(_tray, out var trayRect) || trayRect.Height > trayRect.Width)
        {
            Log.Warn("Taskbar: vertical taskbar is not supported yet");
            return false;
        }

        // Turn our top-level window into a child window, then move it inside the taskbar.
        var style = GetWindowLongPtr(window, GWL_STYLE).ToInt64();
        style = (style & ~(WS_POPUP | WS_CAPTION | WS_THICKFRAME)) | WS_CHILD;
        SetWindowLongPtr(window, GWL_STYLE, new IntPtr(style));

        if (SetParent(window, _rebar) == IntPtr.Zero && GetParent(window) != _rebar)
        {
            Log.Warn("Taskbar: SetParent failed");
            return false;
        }

        _window = window;
        _width = width;
        Log.Info($"Taskbar: attached (scale {Scale:0.00}, height {Height}px)");
        Maintain();
        return true;
    }

    public void SetWidth(int width)
    {
        if (width == _width) return;
        _width = width;
        Maintain();
    }

    public bool Maintain()
    {
        if (!IsAttached) return false;
        if (!GetClientRect(_rebar, out var rebar) || !GetWindowRect(_taskSwitch, out var taskScreen)) return false;

        // Program buttons area, in ReBar coordinates.
        var topLeft = new POINT { X = taskScreen.Left, Y = taskScreen.Top };
        ScreenToClient(_rebar, ref topLeft);

        var maxTaskWidth = rebar.Width - topLeft.X - _width;
        if (maxTaskWidth < 0) maxTaskWidth = 0;
        if (taskScreen.Width != maxTaskWidth)
            MoveWindow(_taskSwitch, topLeft.X, topLeft.Y, maxTaskWidth, taskScreen.Height, true);

        // Our window: right end of the ReBar, full height.
        var target = new NativeMethods.RECT { Left = rebar.Width - _width, Top = 0, Right = rebar.Width, Bottom = rebar.Height };
        if (GetWindowRect(_window, out var ours))
        {
            var ourTopLeft = new POINT { X = ours.Left, Y = ours.Top };
            ScreenToClient(_rebar, ref ourTopLeft);
            var current = new NativeMethods.RECT { Left = ourTopLeft.X, Top = ourTopLeft.Y, Right = ourTopLeft.X + ours.Width, Bottom = ourTopLeft.Y + ours.Height };
            if (!current.Equals(target))
                MoveWindow(_window, target.Left, target.Top, target.Width, target.Height, true);
        }

        return true;
    }

    public int? SampleBackground()
    {
        if (!IsAttached || !GetClientRect(_rebar, out var rebar)) return null;

        // A pixel inside the space we reserved, near its top-left corner (nothing drawn there yet).
        var point = new POINT { X = rebar.Width - _width + 1, Y = 1 };
        ClientToScreen(_rebar, ref point);

        var dc = GetDC(IntPtr.Zero);
        if (dc == IntPtr.Zero) return null;
        try
        {
            var color = GetPixel(dc, point.X, point.Y);
            return color == CLR_INVALID ? null : (int)(color & 0x00FFFFFF);
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, dc);
        }
    }

    public void Detach()
    {
        try
        {
            // Give the space back to the program buttons.
            if (IsWindow(_rebar) && IsWindow(_taskSwitch) &&
                GetClientRect(_rebar, out var rebar) && GetWindowRect(_taskSwitch, out var taskScreen))
            {
                var topLeft = new POINT { X = taskScreen.Left, Y = taskScreen.Top };
                ScreenToClient(_rebar, ref topLeft);
                MoveWindow(_taskSwitch, topLeft.X, topLeft.Y, rebar.Width - topLeft.X, taskScreen.Height, true);
            }

            if (IsWindow(_window)) SetParent(_window, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            Log.Error("Taskbar: detach failed", ex);
        }
        finally
        {
            _window = IntPtr.Zero;
        }
    }

    public void Dispose() => Detach();
}
