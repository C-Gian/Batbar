using Batbar.App.Settings;

namespace Batbar.App.UI;

/// <summary>General settings. Changes are applied when the user presses OK.</summary>
internal sealed class SettingsForm : Form
{
    private static readonly int[] ThresholdChoices = { 5, 10, 15, 20, 25, 30, 40, 50 };

    private readonly FlatComboBox _interval = new() { Width = 180 };
    private readonly FlatComboBox _language = new() { Width = 180 };
    private readonly FlatComboBox _widgetLayout = new() { Width = 180 };
    private readonly FlatCheckBox _autoStart = new();
    private readonly FlatCheckBox _autoUpdate = new();
    private readonly FlatCheckBox _showOff = new();
    private readonly FlatCheckBox _alert = new();
    private readonly FlatComboBox _threshold = new() { Width = 180 };

    public SettingsForm(AppSettings settings)
    {
        DialogStyle.Apply(this);
        Text = Loc.T("SettingsTitle");
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(20, 16, 20, 16);

        var layout = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        // General
        AddSection(layout, Loc.T("SectionGeneral"), first: true);
        _autoStart.Text = Loc.T("StartWithWindows");
        _autoStart.Checked = AutoStart.IsEnabled;
        AddWide(layout, _autoStart);
        _autoUpdate.Text = Loc.T("AutoUpdateCheck");
        _autoUpdate.Checked = settings.AutoUpdateCheck;
        AddWide(layout, _autoUpdate);

        foreach (var seconds in AppSettings.RefreshChoices) _interval.Items.Add(IntervalText(seconds));
        var intervalIndex = Array.IndexOf(AppSettings.RefreshChoices, settings.RefreshSeconds);
        _interval.SelectedIndex = intervalIndex >= 0 ? intervalIndex : 1;
        AddRow(layout, Loc.T("RefreshInterval"), _interval);

        foreach (var (_, name) in Loc.Languages) _language.Items.Add(name);
        var languageIndex = Array.FindIndex(Loc.Languages, l => l.Code == settings.Language);
        _language.SelectedIndex = languageIndex >= 0 ? languageIndex : 0;
        AddRow(layout, Loc.T("Language"), _language);

        // Devices
        AddSection(layout, Loc.T("SectionDevices"));
        _widgetLayout.Items.Add(Loc.T("LayoutCompact"));
        _widgetLayout.Items.Add(Loc.T("LayoutMinimal"));
        _widgetLayout.SelectedIndex = settings.MinimalWidget ? 1 : 0;
        AddRow(layout, Loc.T("WidgetLayout"), _widgetLayout);

        _showOff.Text = Loc.T("ShowOff");
        _showOff.Checked = settings.ShowDisconnected;
        AddWide(layout, _showOff);

        // Alerts
        AddSection(layout, Loc.T("SectionAlerts"));
        _alert.Text = Loc.T("AlertEnabled");
        _alert.Checked = settings.LowBatteryAlert;
        _alert.CheckedChanged += (_, _) => _threshold.Enabled = _alert.Checked;
        AddWide(layout, _alert);
        foreach (var t in ThresholdChoices) _threshold.Items.Add($"{t}%");
        var nearest = ThresholdChoices.OrderBy(t => Math.Abs(t - settings.LowBatteryThreshold)).First();
        _threshold.SelectedIndex = Array.IndexOf(ThresholdChoices, nearest);
        _threshold.Enabled = _alert.Checked;
        AddRow(layout, Loc.T("AlertThreshold"), _threshold);

        // Buttons
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 20, 0, 0) };
        var ok = DialogStyle.Button(Loc.T("Ok"), DialogResult.OK);
        var cancel = DialogStyle.Button(Loc.T("Cancel"), DialogResult.Cancel);
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        layout.Controls.Add(buttons);
        layout.SetColumnSpan(buttons, 2);

        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;
    }

    /// <summary>Copies the choices into <paramref name="settings"/> and applies "start with Windows".</summary>
    public void ApplyTo(AppSettings settings)
    {
        settings.RefreshSeconds = AppSettings.RefreshChoices[Math.Max(0, _interval.SelectedIndex)];
        settings.Language = Loc.Languages[Math.Max(0, _language.SelectedIndex)].Code;
        settings.ShowDisconnected = _showOff.Checked;
        settings.MinimalWidget = _widgetLayout.SelectedIndex == 1;
        settings.AutoUpdateCheck = _autoUpdate.Checked;
        settings.LowBatteryAlert = _alert.Checked;
        settings.LowBatteryThreshold = ThresholdChoices[Math.Max(0, _threshold.SelectedIndex)];
        if (_autoStart.Checked != AutoStart.IsEnabled) AutoStart.Set(_autoStart.Checked);
    }

    private static string IntervalText(int seconds) => seconds switch
    {
        < 60 => $"{seconds} {Loc.T("Seconds")}",
        60 => $"1 {Loc.T("Minute")}",
        _ => $"{seconds / 60} {Loc.T("Minutes")}",
    };

    private static void AddSection(TableLayoutPanel layout, string title, bool first = false)
    {
        var label = new Label
        {
            Text = title,
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 10.5f),
            Margin = new Padding(0, first ? 0 : 18, 0, 8),
        };
        layout.Controls.Add(label);
        layout.SetColumnSpan(label, 2);
    }

    private static void AddWide(TableLayoutPanel layout, Control control)
    {
        control.Margin = new Padding(0, 0, 0, 8);
        layout.Controls.Add(control);
        layout.SetColumnSpan(control, 2);
    }

    private static void AddRow(TableLayoutPanel layout, string label, Control control)
    {
        layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 24, 8) });
        control.Margin = new Padding(0, 0, 0, 8);
        layout.Controls.Add(control);
    }
}
