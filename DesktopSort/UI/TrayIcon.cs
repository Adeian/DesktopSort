using System.Drawing.Drawing2D;
using DesktopSort.Settings;

namespace DesktopSort.UI;

/// <summary>Application context: notification-area icon with the main menu.</summary>
internal sealed class TrayIcon : ApplicationContext
{
    private readonly NotifyIcon _icon;
    private readonly Organizer _org;
    private readonly ToolStripMenuItem _pause = new("Pause organizing");
    private readonly ToolStripMenuItem _lock = new("Lock areas");
    private readonly ToolStripMenuItem _show = new("Show areas");
    private SettingsForm? _settingsForm;

    public TrayIcon(Organizer org)
    {
        _org = org;
        var menu = new ContextMenuStrip();
        var settings = new ToolStripMenuItem("Settings…", null, (_, _) => ShowSettings()) { Font = new Font(menu.Font, FontStyle.Bold) };
        menu.Items.Add(settings);
        menu.Items.Add("Organize now", null, (_, _) => _org.Organize());
        menu.Items.Add(new ToolStripSeparator());
        _pause.Click += (_, _) => _org.SetPaused(!_org.Paused);
        _lock.Click += (_, _) => _org.SetLocked(!_org.Settings.LockAreas);
        _show.Click += (_, _) => _org.SetShowAreas(!_org.Settings.ShowAreas);
        menu.Items.Add(_pause);
        menu.Items.Add(_lock);
        menu.Items.Add(_show);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Re-arrange areas automatically", null, (_, _) => _org.ResetAreaPositions());
        menu.Items.Add("Restore original icon layout…", null, (_, _) =>
        {
            if (MessageBox.Show("Put every icon back where it was before DesktopSort first ran, and pause organizing?",
                    "DesktopSort", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes &&
                !_org.RestoreOriginalLayout())
                MessageBox.Show("No saved original layout was found.", "DesktopSort");
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        menu.Opening += (_, _) => UpdateChecks();

        _icon = new NotifyIcon
        {
            Icon = CreateAppIcon(SystemInformation.SmallIconSize),
            Text = "DesktopSort",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => ShowSettings();

        _org.SettingsRequested += (_, _) => ShowSettings();
        _org.StateChanged += (_, _) => UpdateChecks();
        UpdateChecks();
    }

    private void UpdateChecks()
    {
        _pause.Checked = _org.Paused;
        _lock.Checked = _org.Settings.LockAreas;
        _show.Checked = _org.Settings.ShowAreas;
        var managed = _org.LastItems.Count(i => i.Area != null);
        var text = $"DesktopSort - {managed} icons in {_org.Settings.Areas.Count(a => a.Enabled)} areas" + (_org.Paused ? " (paused)" : "");
        _icon.Text = text.Length > 63 ? text[..63] : text;
    }

    public void ShowSettings()
    {
        if (_settingsForm is { IsDisposed: false })
        {
            _settingsForm.WindowState = FormWindowState.Normal;
            _settingsForm.Activate();
            return;
        }
        _settingsForm = new SettingsForm(_org);
        _settingsForm.FormClosed += (_, _) => _settingsForm = null;
        _settingsForm.Show();
        _settingsForm.Activate();
    }

    protected override void ExitThreadCore()
    {
        _settingsForm?.Close();
        _icon.Visible = false;
        _icon.Dispose();
        _org.Save();
        _org.Dispose();
        base.ExitThreadCore();
    }

    /// <summary>The application icon (embedded app.ico) at the requested size.</summary>
    public static Icon CreateAppIcon(Size? size = null)
    {
        try
        {
            using var stream = typeof(TrayIcon).Assembly.GetManifestResourceStream("DesktopSort.app.ico");
            if (stream != null) return new Icon(stream, size ?? new Size(32, 32));
        }
        catch { }
        return DrawAppIcon();
    }

    /// <summary>Fallback: draws the application icon, a 2x2 grid of coloured tiles.</summary>
    private static Icon DrawAppIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            var colors = new[] { Color.FromArgb(46, 125, 50), Color.FromArgb(192, 138, 0), Color.FromArgb(21, 101, 192), Color.FromArgb(198, 40, 40) };
            for (int i = 0; i < 4; i++)
            {
                int x = 2 + (i % 2) * 15, y = 2 + (i / 2) * 15;
                using var b = new SolidBrush(colors[i]);
                using var path = AreaWindow.RoundedRect(new RectangleF(x, y, 13, 13), 3);
                g.FillPath(b, path);
                using var w = new SolidBrush(Color.FromArgb(230, 255, 255, 255));
                g.FillRectangle(w, x + 3, y + 6, 7, 2);
            }
        }
        var h = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(h).Clone();
        DestroyIcon(h);
        return icon;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}
