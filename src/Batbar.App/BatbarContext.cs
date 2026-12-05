using System.Diagnostics;
using System.Text;
using Batbar.App.Settings;
using Batbar.App.UI;
using Batbar.Core.Diagnostics;
using Batbar.Core.Models;
using Batbar.Core.Monitoring;
using Batbar.Core.Providers;
using Batbar.Core.Providers.Bluetooth;
using Batbar.Core.Providers.Logitech;
using Batbar.Taskbar;

namespace Batbar.App;

/// <summary>
/// The app's "brain": owns settings, the battery monitor, the menu and the widget, and keeps the
/// widget inside the taskbar. The widget is NOT the main form, because Explorer destroys it when it
/// restarts: we just make a new one.
/// </summary>
internal sealed class BatbarContext : ApplicationContext
{
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly BatteryMonitor _monitor;
    private readonly System.Windows.Forms.Timer _keeper = new() { Interval = 1000 };
    private readonly SynchronizationContext _ui;
    private readonly NotifyIcon _trayIcon;
    private readonly HashSet<string> _lowBatteryAlerted = new();
    private ITaskbarHost? _host;
    private WidgetForm? _widget;
    private IReadOnlyList<DeviceBattery> _rawDevices = Array.Empty<DeviceBattery>();
    private DateTime _nextAttachAttempt = DateTime.MinValue;
    private int _attachFailures;
    private bool _dialogOpen;
    private readonly EventWaitHandle _exitEvent = new(false, EventResetMode.AutoReset, Program.ExitEventName);
    private readonly RegisteredWaitHandle _exitWait;

    public BatbarContext()
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        Loc.Language = _settings.Language;

        _monitor = new BatteryMonitor(new IBatteryProvider[] { new LogitechProvider(), new BluetoothProvider() },
            TimeSpan.FromSeconds(_settings.RefreshSeconds));
        _monitor.Updated += (_, devices) => _ui.Post(_ => OnDevicesUpdated(devices), null);

        _keeper.Tick += (_, _) => KeepEmbedded();
        _keeper.Start();

        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        // Notification-area icon: always reachable, even with no device connected.
        var trayMenu = ModernMenu.Create();
        trayMenu.Opening += (_, e) =>
        {
            trayMenu.Items.Clear();
            FillMenu(trayMenu, null);
            e.Cancel = false;
        };
        _trayIcon = new NotifyIcon
        {
            Icon = AppIcon.Small,
            Text = "batbar",
            ContextMenuStrip = trayMenu,
            Visible = true,
        };
        // Left click opens the same menu as right click (like the device boxes).
        _trayIcon.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) OpenTrayMenu();
        };

        // "batbar.exe --exit" (installer / uninstaller) asks us to close cleanly.
        _exitWait = ThreadPool.RegisterWaitForSingleObject(_exitEvent,
            (_, _) => _ui.Post(_ => { Log.Info("Exit requested from command line"); ExitThread(); }, null),
            null, Timeout.Infinite, executeOnlyOnce: true);

        KeepEmbedded();
        _monitor.Start();
    }

    // ---------------------------------------------------------------
    // Devices
    // ---------------------------------------------------------------
    private void OnDevicesUpdated(IReadOnlyList<DeviceBattery> devices)
    {
        _rawDevices = devices;
        CheckLowBattery(devices);
        UpdateWidget();
    }

    private void UpdateWidget()
    {
        if (_widget is not { IsDisposed: false }) return;
        _widget.SetDevices(_settings.Apply(_rawDevices));
        _host?.SetWidth(_widget.DesiredWidth);
    }

    private void CheckLowBattery(IReadOnlyList<DeviceBattery> devices)
    {
        foreach (var d in devices)
        {
            if (d.Percent is not int percent || !d.Connected) continue;

            var charging = d.Charging is ChargingState.Charging or ChargingState.Full;
            if (charging || percent > _settings.LowBatteryThreshold + 5)
            {
                _lowBatteryAlerted.Remove(d.Id); // re-arm once it has been charged
                continue;
            }

            if (!_settings.LowBatteryAlert || percent > _settings.LowBatteryThreshold) continue;
            if (_settings.Hidden.ContainsKey(d.Id) || !_lowBatteryAlerted.Add(d.Id)) continue;

            var name = _settings.CustomNames.TryGetValue(d.Id, out var custom) ? custom : d.Name;
            _trayIcon.ShowBalloonTip(8000, Loc.T("LowBatteryTitle"), Loc.T("LowBatteryText", name, percent), ToolTipIcon.Warning);
            Log.Info($"Low battery alert: {name} {percent}%");
        }
    }

    // ---------------------------------------------------------------
    // Menu
    // ---------------------------------------------------------------
    private void ShowMenu(DeviceBattery? device)
    {
        var menu = ModernMenu.Create();
        FillMenu(menu, device);
        menu.Closed += (_, _) => _ui.Post(_ => menu.Dispose(), null);
        menu.Show(Cursor.Position);
    }

    private void OpenTrayMenu()
    {
        // NotifyIcon only opens its menu on right click; its internal method also handles focus
        // correctly (the menu closes when clicking elsewhere), so we call it.
        try
        {
            typeof(NotifyIcon).GetMethod("ShowContextMenu",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.Invoke(_trayIcon, null);
        }
        catch (Exception ex)
        {
            Log.Error("Cannot open the tray menu", ex);
        }
    }

    private void FillMenu(ContextMenuStrip menu, DeviceBattery? device)
    {
        if (device is not null)
        {
            // Device section.
            var raw = _rawDevices.FirstOrDefault(d => d.Id == device.Id) ?? device;
            var status = !device.Connected ? Loc.T("Off")
                : device.Percent is int p ? $"{p}%" + (device.Charging == ChargingState.Charging ? $" · {Loc.T("Charging")}" : "")
                : Loc.T("BatteryUnknown");
            menu.Items.Add(new ToolStripMenuItem($"{device.Name}   {status}")
            {
                Enabled = false,
                Font = new Font(menu.Font, FontStyle.Bold),
            });
            menu.Items.Add(new ToolStripSeparator());

            menu.Items.Add(Loc.T("Rename"), null, (_, _) => Rename(raw));
            if (_settings.CustomNames.ContainsKey(device.Id))
                menu.Items.Add(Loc.T("ResetName"), null, (_, _) => Change(() => _settings.CustomNames.Remove(device.Id)));

            var icon = new ToolStripMenuItem(Loc.T("Icon"));
            menu.Items.Add(icon);
            var hasCustomKind = _settings.CustomKinds.TryGetValue(device.Id, out var customKind);
            icon.DropDownItems.Add(new ToolStripMenuItem(Loc.T("KindAuto"), null, (_, _) => Change(() => _settings.CustomKinds.Remove(device.Id)))
            {
                Checked = !hasCustomKind,
            });
            foreach (var kind in new[] { DeviceKind.Mouse, DeviceKind.Keyboard, DeviceKind.Headset, DeviceKind.Controller, DeviceKind.Unknown })
            {
                icon.DropDownItems.Add(new ToolStripMenuItem(Loc.T("Kind" + kind), null, (_, _) => Change(() => _settings.CustomKinds[device.Id] = kind))
                {
                    Checked = hasCustomKind && customKind == kind,
                });
            }

            menu.Items.Add(Loc.T("Hide"), null, (_, _) => Change(() => _settings.Hidden[device.Id] = device.Name));
            menu.Items.Add(new ToolStripSeparator());
        }

        // General section.
        menu.Items.Add(Loc.T("RefreshNow"), null, (_, _) => _ = _monitor.RefreshAsync());

        if (_settings.Hidden.Count > 0)
        {
            var hidden = new ToolStripMenuItem(Loc.T("HiddenDevices"));
            menu.Items.Add(hidden);
            foreach (var (id, name) in _settings.Hidden.ToList())
                hidden.DropDownItems.Add($"{Loc.T("Show")}: {name}", null, (_, _) => Change(() => _settings.Hidden.Remove(id)));
        }

        menu.Items.Add(new ToolStripMenuItem(Loc.T("StartWithWindows"), null, (_, _) => AutoStart.Set(!AutoStart.IsEnabled))
        {
            Checked = AutoStart.IsEnabled,
        });
        menu.Items.Add(Loc.T("Settings"), null, (_, _) => OpenSettings());

        var diagnostics = new ToolStripMenuItem(Loc.T("Diagnostics"));
        menu.Items.Add(diagnostics);
        diagnostics.DropDownItems.Add(Loc.T("CopyReport"), null, (_, _) => CopyReport());
        diagnostics.DropDownItems.Add(Loc.T("OpenLogFolder"), null, (_, _) => OpenLogFolder());

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Loc.T("Exit"), null, (_, _) => ExitThread());
    }

    /// <summary>Changes a setting, saves it and redraws the widget.</summary>
    private void Change(Action change)
    {
        change();
        _settings.Save();
        UpdateWidget();
    }

    private void Rename(DeviceBattery raw)
    {
        if (_dialogOpen) return;
        _dialogOpen = true;
        try
        {
            var current = _settings.CustomNames.TryGetValue(raw.Id, out var custom) ? custom : raw.Name;
            using var dialog = new RenameDialog(current);
            if (dialog.ShowDialog() != DialogResult.OK) return;

            Change(() =>
            {
                if (dialog.NewName.Length == 0 || dialog.NewName == raw.Name) _settings.CustomNames.Remove(raw.Id);
                else _settings.CustomNames[raw.Id] = dialog.NewName;
            });
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private void OpenSettings()
    {
        if (_dialogOpen) return;
        _dialogOpen = true;
        try
        {
            using var form = new SettingsForm(_settings);
            if (form.ShowDialog() != DialogResult.OK) return;

            Change(() => form.ApplyTo(_settings));
            Loc.Language = _settings.Language;
            _monitor.SetInterval(TimeSpan.FromSeconds(_settings.RefreshSeconds));
            _lowBatteryAlerted.Clear();
            CheckLowBattery(_rawDevices);
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private void CopyReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"batbar {typeof(BatbarContext).Assembly.GetName().Version} · Windows {Environment.OSVersion.Version}");
        sb.AppendLine($"Taskbar scale: {_host?.Scale:0.00}");
        foreach (var d in _rawDevices)
            sb.AppendLine($"- {d.Name} [{d.Id}] kind={d.Kind} percent={(d.Percent?.ToString() ?? "?")} charging={d.Charging} connected={d.Connected} provider={d.Provider} detail={d.Detail}");
        if (_rawDevices.Count == 0) sb.AppendLine("(no devices)");

        try
        {
            Clipboard.SetText(sb.ToString());
            _trayIcon.ShowBalloonTip(3000, "batbar", Loc.T("ReportCopied"), ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            Log.Error("Cannot copy the report to the clipboard", ex);
        }
    }

    private static void OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(Log.Folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Log.Folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("Cannot open the log folder", ex);
        }
    }

    // ---------------------------------------------------------------
    // Taskbar embedding
    // ---------------------------------------------------------------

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

            Log.Info($"Widget: building (scale {_host.Scale:0.00}, {_rawDevices.Count} device(s) known)");
            var widget = new WidgetForm(_host.Scale);
            widget.MenuRequested += (_, device) => ShowMenu(device);
            widget.SetDevices(_settings.Apply(_rawDevices));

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
        _exitWait.Unregister(null);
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
            _exitEvent.Dispose();
        }
        base.Dispose(disposing);
    }
}
