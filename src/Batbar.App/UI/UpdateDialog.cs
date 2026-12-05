using Batbar.App.Update;
using Batbar.Core.Diagnostics;

namespace Batbar.App.UI;

/// <summary>
/// "A new version is available": version, changelog, and one button that downloads and installs it
/// in the background. Closes with DialogResult.OK when the update has started: the app must exit then.
/// </summary>
internal sealed class UpdateDialog : Form
{
    private readonly UpdateInfo _info;
    private readonly Button _update;
    private readonly Button _later;
    private readonly ThinProgressBar _progress = new() { Height = 4, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0), Visible = false };
    private readonly Label _status = new() { AutoSize = true, Margin = new Padding(0, 6, 0, 0), Text = "" };
    private CancellationTokenSource? _cts;

    public UpdateDialog(UpdateInfo info)
    {
        _info = info;
        DialogStyle.Apply(this);
        Text = Loc.T("UpdateTitle");
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(20, 16, 20, 16);

        var p = Palette.Current;
        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };

        layout.Controls.Add(new Label
        {
            Text = Loc.T("UpdateHeadline", info.Version),
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 12f),
            Margin = new Padding(0, 0, 0, 2),
        });
        var current = new Label { Text = Loc.T("UpdateCurrent", Updater.Current), AutoSize = true, Margin = new Padding(0, 0, 0, 12) };
        layout.Controls.Add(current);

        layout.Controls.Add(new Label { Text = Loc.T("UpdateWhatsNew"), AutoSize = true, Font = new Font("Segoe UI Semibold", 9.5f), Margin = new Padding(0, 0, 0, 6) });

        // Changelog in a bordered box (a 1 px panel around a borderless text box looks cleaner than FixedSingle).
        var notes = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.None,
            Text = info.Notes.Length > 0 ? info.Notes : Loc.T("UpdateNoNotes"),
            Dock = DockStyle.Fill,
            TabStop = false,
        };
        var notesBox = new Panel { Size = new Size(460, 200), Padding = new Padding(10, 8, 4, 8), Margin = Padding.Empty };
        notesBox.Controls.Add(notes);
        notesBox.Paint += (_, e) =>
        {
            using var pen = new Pen(p.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, notesBox.Width - 1, notesBox.Height - 1);
        };
        layout.Controls.Add(notesBox);

        layout.Controls.Add(_progress);
        layout.Controls.Add(_status);

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 16, 0, 0) };
        _update = DialogStyle.Button(Loc.T("UpdateNow"), DialogResult.None);
        _update.Tag = DialogStyle.PrimaryTag;
        _later = DialogStyle.Button(Loc.T("UpdateLater"), DialogResult.Cancel);
        buttons.Controls.Add(_later);
        buttons.Controls.Add(_update);
        layout.Controls.Add(buttons);

        Controls.Add(layout);
        AcceptButton = _update;
        CancelButton = _later;

        _update.Click += async (_, _) => await RunUpdateAsync();
        Load += (_, _) =>
        {
            // After the shared styling: the notes keep the surface color, the secondary line is muted.
            notesBox.BackColor = p.Surface;
            notes.BorderStyle = BorderStyle.None;
            notes.BackColor = p.Surface;
            notes.ForeColor = p.Text;
            current.ForeColor = p.MutedText;
            _status.ForeColor = p.MutedText;
            _progress.Palette = p;
        };
        Shown += (_, _) => _update.Focus();
        FormClosing += (_, _) => _cts?.Cancel();
    }

    private async Task RunUpdateAsync()
    {
        _update.Enabled = false;
        _later.Enabled = true;
        _progress.Visible = true;
        _progress.Value = 0;
        _status.ForeColor = Palette.Current.MutedText;
        _status.Text = Loc.T("UpdateDownloading", 0);

        _cts = new CancellationTokenSource();
        try
        {
            var progress = new Progress<double>(f =>
            {
                _progress.Value = f;
                _status.Text = Loc.T("UpdateDownloading", (int)(f * 100));
            });
            var file = await Updater.DownloadAsync(_info, progress, _cts.Token);

            _status.Text = Loc.T("UpdateInstalling");
            _later.Enabled = false;
            Refresh();
            Updater.Apply(file);

            DialogResult = DialogResult.OK; // the app exits; the new version starts by itself
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            // Closed while downloading.
        }
        catch (Exception ex)
        {
            Log.Error("Update failed", ex);
            _progress.Visible = false;
            _status.ForeColor = Color.FromArgb(0xFF, 0x99, 0xA4);
            if (!Palette.Current.Dark) _status.ForeColor = Color.FromArgb(0xC4, 0x2B, 0x1C);
            _status.Text = Loc.T("UpdateFailed");
            _update.Text = Loc.T("UpdateRetry");
            _update.Enabled = true;
            _later.Enabled = true;
        }
    }

    /// <summary>Thin rounded progress bar in the accent color.</summary>
    private sealed class ThinProgressBar : Control
    {
        private double _value;

        public ThinProgressBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        public Palette Palette { get; set; } = Palette.Current;

        public double Value
        {
            get => _value;
            set { _value = Math.Clamp(value, 0, 1); Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Palette.Window);
            using var track = new SolidBrush(Palette.Border);
            using var fill = new SolidBrush(Palette.Accent);
            e.Graphics.FillRectangle(track, 0, 0, Width, Height);
            e.Graphics.FillRectangle(fill, 0, 0, (float)(Width * _value), Height);
        }
    }
}
