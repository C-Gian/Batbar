namespace Batbar.App.UI;

/// <summary>Shared look for batbar's small windows (font, colors following the Windows app theme).</summary>
internal static class DialogStyle
{
    public static void Apply(Form form)
    {
        var dark = ModernMenu.IsDarkTheme();
        form.Font = new Font("Segoe UI", 9.5f);
        form.BackColor = dark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 243, 243);
        form.ForeColor = dark ? Color.White : Color.FromArgb(26, 26, 26);
        form.FormBorderStyle = FormBorderStyle.FixedDialog;
        form.MaximizeBox = false;
        form.MinimizeBox = false;
        form.StartPosition = FormStartPosition.CenterScreen;
        form.ShowInTaskbar = true;
        form.Icon = AppIcon.Small;
        form.AutoScaleMode = AutoScaleMode.Dpi;
        form.TopMost = true;
    }

    public static Button Button(string text, DialogResult result) => new()
    {
        Text = text,
        DialogResult = result,
        AutoSize = true,
        MinimumSize = new Size(88, 30),
        FlatStyle = FlatStyle.System,
        Margin = new Padding(8, 0, 0, 0),
    };
}

/// <summary>Asks for a device's display name.</summary>
internal sealed class RenameDialog : Form
{
    private readonly TextBox _name;

    public RenameDialog(string currentName)
    {
        DialogStyle.Apply(this);
        Text = Loc.T("RenameTitle");
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
        layout.Controls.Add(new Label { Text = Loc.T("RenamePrompt"), AutoSize = true, Margin = new Padding(0, 0, 0, 6) });

        _name = new TextBox { Text = currentName, Width = 300, Margin = new Padding(0, 0, 0, 16) };
        layout.Controls.Add(_name);

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
        var ok = DialogStyle.Button(Loc.T("Ok"), DialogResult.OK);
        var cancel = DialogStyle.Button(Loc.T("Cancel"), DialogResult.Cancel);
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        layout.Controls.Add(buttons);

        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;
        Shown += (_, _) => { _name.SelectAll(); _name.Focus(); };
    }

    public string NewName => _name.Text.Trim();
}
