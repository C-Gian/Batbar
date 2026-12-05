namespace Batbar.App.UI;

/// <summary>Colors of batbar's windows, following the Windows app theme (dark or light).</summary>
internal sealed record Palette(
    bool Dark, Color Window, Color Surface, Color SurfaceHover, Color Border, Color Text, Color MutedText,
    Color Accent, Color AccentHover, Color AccentText)
{
    public static Palette Current => ModernMenu.IsDarkTheme()
        ? new(true, Color.FromArgb(32, 32, 32), Color.FromArgb(45, 45, 45), Color.FromArgb(55, 55, 55),
              Color.FromArgb(70, 70, 70), Color.White, Color.FromArgb(170, 170, 170),
              Color.FromArgb(76, 194, 255), Color.FromArgb(98, 205, 255), Color.Black)
        : new(false, Color.FromArgb(243, 243, 243), Color.White, Color.FromArgb(246, 246, 246),
              Color.FromArgb(208, 208, 208), Color.FromArgb(26, 26, 26), Color.FromArgb(96, 96, 96),
              Color.FromArgb(0, 95, 184), Color.FromArgb(0, 84, 166), Color.White);
}

/// <summary>Shared look for batbar's small windows: one palette for every control, dark title bar in dark mode.</summary>
internal static class DialogStyle
{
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
                    var primary = b.DialogResult == DialogResult.OK;
                    b.FlatStyle = FlatStyle.Flat;
                    b.UseVisualStyleBackColor = false;
                    b.BackColor = primary ? p.Accent : p.Surface;
                    b.ForeColor = primary ? p.AccentText : p.Text;
                    b.FlatAppearance.BorderColor = primary ? p.Accent : p.Border;
                    b.FlatAppearance.MouseOverBackColor = primary ? p.AccentHover : p.SurfaceHover;
                    b.FlatAppearance.MouseDownBackColor = primary ? p.Accent : p.Border;
                    b.Cursor = Cursors.Hand;
                    break;

                case ComboBox combo:
                    StyleCombo(combo, p);
                    break;

                case TextBox t:
                    t.BorderStyle = BorderStyle.FixedSingle;
                    t.BackColor = p.Surface;
                    t.ForeColor = p.Text;
                    break;

                case CheckBox cb:
                    cb.FlatStyle = FlatStyle.Flat;
                    cb.FlatAppearance.BorderColor = p.Border;
                    cb.FlatAppearance.CheckedBackColor = p.Surface;
                    cb.FlatAppearance.MouseOverBackColor = p.SurfaceHover;
                    cb.BackColor = p.Window;
                    cb.ForeColor = p.Text;
                    cb.Cursor = Cursors.Hand;
                    break;

                case Label l:
                    l.ForeColor = p.Text;
                    break;
            }

            if (c.HasChildren) StyleTree(c, p);
        }
    }

    /// <summary>Flat combo box drawn with the palette (the system one stays white in dark mode).</summary>
    private static void StyleCombo(ComboBox combo, Palette p)
    {
        combo.FlatStyle = FlatStyle.Flat;
        combo.BackColor = p.Surface;
        combo.ForeColor = p.Text;
        combo.DrawMode = DrawMode.OwnerDrawFixed;
        combo.ItemHeight = (int)(combo.Font.Height * 1.5);
        combo.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            var selected = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
            using var back = new SolidBrush(selected ? p.SurfaceHover : p.Surface);
            e.Graphics.FillRectangle(back, e.Bounds);
            var text = combo.GetItemText(combo.Items[e.Index]);
            var bounds = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, e.Bounds.Width - 6, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, text, combo.Font, bounds, p.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        };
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
