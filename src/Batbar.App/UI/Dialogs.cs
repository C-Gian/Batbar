namespace Batbar.App.UI;

/// <summary>Colors of batbar's windows, following the Windows app theme (dark or light).</summary>
internal sealed record Palette(
    bool Dark, Color Window, Color Surface, Color SurfaceHover, Color Border, Color Text, Color MutedText,
    Color Accent, Color AccentHover, Color AccentText)
{
    /// <summary>
    /// Windows 11 "Fluent" colors: the standard dark/light palette used by Windows' own settings,
    /// with the classic Microsoft blue (#0078D4) for the main button and checked boxes.
    /// </summary>
    public static Palette Current => ModernMenu.IsDarkTheme()
        ? new(true,
              Window: Color.FromArgb(0x20, 0x20, 0x20),
              Surface: Color.FromArgb(0x2D, 0x2D, 0x2D),
              SurfaceHover: Color.FromArgb(0x37, 0x37, 0x37),
              Border: Color.FromArgb(0x3F, 0x3F, 0x3F),
              Text: Color.FromArgb(0xFF, 0xFF, 0xFF),
              MutedText: Color.FromArgb(0xC5, 0xC5, 0xC5),
              Accent: Color.FromArgb(0x00, 0x78, 0xD4),
              AccentHover: Color.FromArgb(0x1A, 0x86, 0xD9),
              AccentText: Color.White)
        : new(false,
              Window: Color.FromArgb(0xF3, 0xF3, 0xF3),
              Surface: Color.FromArgb(0xFF, 0xFF, 0xFF),
              SurfaceHover: Color.FromArgb(0xF6, 0xF6, 0xF6),
              Border: Color.FromArgb(0xD1, 0xD1, 0xD1),
              Text: Color.FromArgb(0x1A, 0x1A, 0x1A),
              MutedText: Color.FromArgb(0x5F, 0x5F, 0x5F),
              Accent: Color.FromArgb(0x00, 0x78, 0xD4),
              AccentHover: Color.FromArgb(0x10, 0x6E, 0xBE),
              AccentText: Color.White);
}

/// <summary>Shared look for batbar's small windows: one palette for every control, dark title bar in dark mode.</summary>
internal static class DialogStyle
{
    /// <summary>Button.Tag value that marks the main (accent) button when it does not close the window.</summary>
    public const string PrimaryTag = "primary";

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static void Apply(Form form)
    {
        var p = Palette.Current;
        form.Font = new Font("Segoe UI", 9.5f);
        form.BackColor = p.Window;
        form.ForeColor = p.Text;
        form.FormBorderStyle = FormBorderStyle.FixedDialog;
        form.MaximizeBox = false;
        form.MinimizeBox = false;
        form.StartPosition = FormStartPosition.CenterScreen;
        form.ShowInTaskbar = true;
        form.Icon = AppIcon.Small;
        form.AutoScaleMode = AutoScaleMode.Dpi;
        form.TopMost = true;

        form.HandleCreated += (_, _) =>
        {
            // Dark title bar (attribute 20 on recent Windows 10/11, 19 on older Windows 10 builds).
            var on = p.Dark ? 1 : 0;
            if (DwmSetWindowAttribute(form.Handle, 20, ref on, sizeof(int)) != 0)
                DwmSetWindowAttribute(form.Handle, 19, ref on, sizeof(int));
        };
        form.Load += (_, _) => StyleTree(form, p);
    }

    /// <summary>Applies the palette to every control in the window.</summary>
    private static void StyleTree(Control root, Palette p)
    {
        foreach (Control c in root.Controls)
        {
            switch (c)
            {
                case Button b:
                    var primary = b.DialogResult == DialogResult.OK || Equals(b.Tag, PrimaryTag);
                    b.FlatStyle = FlatStyle.Flat;
                    b.UseVisualStyleBackColor = false;
                    b.BackColor = primary ? p.Accent : p.Surface;
                    b.ForeColor = primary ? p.AccentText : p.Text;
                    b.FlatAppearance.BorderColor = primary ? p.Accent : p.Border;
                    b.FlatAppearance.MouseOverBackColor = primary ? p.AccentHover : p.SurfaceHover;
                    b.FlatAppearance.MouseDownBackColor = primary ? p.Accent : p.Border;
                    b.Cursor = Cursors.Hand;
                    break;

                case FlatComboBox combo:
                    combo.Palette = p;
                    break;

                case FlatCheckBox check:
                    check.Palette = p;
                    break;

                case TextBox t:
                    t.BorderStyle = BorderStyle.FixedSingle;
                    t.BackColor = p.Surface;
                    t.ForeColor = p.Text;
                    break;

                case Label l:
                    l.ForeColor = p.Text;
                    break;
            }

            if (c.HasChildren) StyleTree(c, p);
        }
    }

    public static Button Button(string text, DialogResult result) => new()
    {
        Text = text,
        DialogResult = result,
        AutoSize = true,
        MinimumSize = new Size(96, 32),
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
