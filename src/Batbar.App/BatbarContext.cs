using Batbar.Core.Diagnostics;
using Batbar.Core.Models;
using Batbar.Core.Monitoring;
using Batbar.Core.Providers;
using Batbar.Core.Providers.Bluetooth;
using Batbar.Core.Providers.Logitech;
using Batbar.Taskbar;

namespace Batbar.App;

/// <summary>
/// The app's "brain": owns the battery monitor and the widget, and keeps the widget inside the taskbar.
/// The widget is NOT the main form, because Explorer destroys it when it restarts: we just make a new one.
/// </summary>
internal sealed class BatbarContext : ApplicationContext
{
    private readonly BatteryMonitor _monitor;
    private readonly System.Windows.Forms.Timer _keeper = new() { Interval = 1000 };
    private readonly SynchronizationContext _ui;
    private readonly NotifyIcon _trayIcon;
    private ITaskbarHost? _host;
    private WidgetForm? _widget;
    private IReadOnlyList<DeviceBattery> _devices = Array.Empty<DeviceBattery>();
    private DateTime _nextAttachAttempt = DateTime.MinValue;
    private int _attachFailures;

    public BatbarContext()
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        _monitor = new BatteryMonitor(new IBatteryProvider[] { new LogitechProvider(), new BluetoothProvider() },
            TimeSpan.FromSeconds(60));
        _monitor.Updated += (_, devices) => _ui.Post(_ => OnDevicesUpdated(devices), null);

        _keeper.Tick += (_, _) => KeepEmbedded();
        _keeper.Start();

        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        // Always-available way to reach the menu, even with no device connected.
        var trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add(UiText.RefreshNow, null, (_, _) => _ = _monitor.RefreshAsync());
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add(UiText.Exit, null, (_, _) => ExitThread());
        _trayIcon = new NotifyIcon
        {
            Icon = AppIcon.Small,
            Text = "batbar",
            ContextMenuStrip = trayMenu,
            Visible = true,
        };

        KeepEmbedded();
        _monitor.Start();
    }

    private void OnDevicesUpdated(IReadOnlyList<DeviceBattery> devices)
    {
        _devices = devices;
        if (_widget is { IsDisposed: false })
        {
            _widget.SetDevices(devices);
            _host?.SetWidth(_widget.DesiredWidth);
        }
    }

    /// <summary>Every second: make sure the widget exists and is still inside the taskbar.</summary>
    private void KeepEmbedded()
    {
        try
        {
            if (_host is not null && _widget is { IsDisposed: false } && _host.Maintain())
            {
                // Display scale changed (e.g. 100% → 125%): rebuild the widget at the new size.
                if (Math.Abs(_host.Scale - _widget.TaskbarScale) < 0.01f) return;
                Log.Info($"Taskbar scale changed to {_host.Scale:0.00}, rebuilding widget");
            }

            // First start, or the embedding was lost (e.g. Explorer restarted): rebuild everything.
            DestroyWidget();
            if (DateTime.UtcNow < _nextAttachAttempt) return;

            _host = TaskbarHostFactory.Create();
            if (_host is null) return; // unsupported Windows version (checked at startup)

            Log.Info($"Widget: building (scale {_host.Scale:0.00}, {_devices.Count} device(s) known)");
            var widget = new WidgetForm(_host.Scale);
            widget.MenuRequested += (_, device) => ShowMenu(device);
            widget.SetDevices(_devices);

            if (!_host.Attach(widget.Handle, widget.DesiredWidth))
            {
                widget.Dispose();
                _host.Dispose();
                _host = null;
                // Explorer may still be starting: retry soon, then less and less often (max every 30 s).
                _attachFailures++;
                _nextAttachAttempt = DateTime.UtcNow.AddSeconds(Math.Min(30, _attachFailures * 2));
                return;
            }

            _attachFailures = 0;

            widget.SetBackgroundSample(ToColor(_host.SampleBackground()));
            widget.Show();
            _widget = widget;
        }
        catch (Exception ex)
        {
            Log.Error("Keeping the widget in the taskbar failed", ex);
        }
    }

    private void ShowMenu(DeviceBattery? device)
    {
        var menu = new ContextMenuStrip();
        if (device is not null)
        {
            menu.Items.Add(new ToolStripMenuItem(device.Name) { Enabled = false });
            menu.Items.Add(new ToolStripSeparator());
        }
        menu.Items.Add(UiText.RefreshNow, null, (_, _) => _ = _monitor.RefreshAsync());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(UiText.Exit, null, (_, _) => ExitThread());
        menu.Closed += (_, _) => _ui.Post(_ => menu.Dispose(), null);
        menu.Show(Cursor.Position);
    }

    private static Color? ToColor(int? colorRef) => colorRef is int c
        ? Color.FromArgb(c & 0xFF, (c >> 8) & 0xFF, (c >> 16) & 0xFF)
        : null;

    /// <summary>Light/dark theme or accent changed: redraw with the new colors.</summary>
    private void OnUserPreferenceChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (_widget is not { IsDisposed: false } || _host is null) return;
        _widget.ApplyTheme();
        _widget.Hide();
        _widget.SetBackgroundSample(ToColor(_host.SampleBackground()));
        _widget.Show();
    }

    private void DestroyWidget()
    {
        try
        {
            _host?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error("Detaching from the taskbar failed", ex);
        }
        _host = null;

        if (_widget is not null)
        {
            try { _widget.Dispose(); } catch { /* the handle may already be gone with Explorer */ }
            _widget = null;
        }
    }

    protected override void ExitThreadCore()
    {
        _keeper.Stop();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _monitor.Dispose();
        DestroyWidget();
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _keeper.Dispose();
        }
        base.Dispose(disposing);
    }
}
